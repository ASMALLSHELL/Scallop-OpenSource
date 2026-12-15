using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace Unity2DGems.BinarySave
{
    /// <summary>Implement this interface on any pure-data save class. Read fields in the exact same order you write them.</summary>
    public interface IBinarySaveData
    {
        void WriteBinary(BinarySaveWriter w, int version);
        void ReadBinary(BinarySaveReader r, int version);
    }

    /// <summary>Tracks cumulative allocations while decoding so corrupt length prefixes fail before causing OutOfMemory.</summary>
    public sealed class DecodeBudget
    {
        long _remaining;
        public DecodeBudget(long maxElements = 16_000_000) { _remaining = maxElements; }
        public void Take(int count)
        {
            if (count < 0 || (_remaining -= count) < 0)
                throw new InvalidDataException("Save allocation budget exceeded.");
        }
    }

    public sealed class BinarySaveWriter
    {
        readonly BinaryWriter _w;
        readonly DecodeBudget _budget;

        public BinarySaveWriter(BinaryWriter writer, DecodeBudget budget = null)
        {
            _w = writer ?? throw new ArgumentNullException(nameof(writer));
            _budget = budget ?? new DecodeBudget();
        }

        public void Write(int v) => _w.Write(v);
        public void Write(long v) => _w.Write(v);
        public void Write(float v) => _w.Write(v);
        public void Write(ushort v) => _w.Write(v);
        public void Write(byte v) => _w.Write(v);
        public void Write(bool v) => _w.Write((byte)(v ? 1 : 0));

        public void WriteEnum<TEnum>(TEnum value) where TEnum : struct, Enum
        {
            if (!Enum.IsDefined(typeof(TEnum), value))
                throw new InvalidDataException($"Invalid enum value {value} for {typeof(TEnum).Name}.");
            _w.Write(Convert.ToInt32(value));
        }

        public void WriteString(string value, int maxUtf8Bytes = 4096)
        {
            if (value == null) { _w.Write(-1); return; }
            var bytes = Encoding.UTF8.GetBytes(value);
            if (bytes.Length > maxUtf8Bytes) throw new InvalidDataException("String exceeds maximum save length.");
            _budget.Take(bytes.Length);
            _w.Write(bytes.Length);
            _w.Write(bytes);
        }

        public void WriteBytes(byte[] bytes, int maxLength = 1_048_576)
        {
            if (bytes == null) { _w.Write(-1); return; }
            if (bytes.Length > maxLength) throw new InvalidDataException("Byte array too long.");
            _budget.Take(bytes.Length);
            _w.Write(bytes.Length);
            _w.Write(bytes);
        }

        public void WriteArray<T>(T[] array, Action<BinarySaveWriter, T> writeItem, int maxLength = 1_048_576)
        {
            if (array == null) { _w.Write(-1); return; }
            if (array.Length > maxLength) throw new InvalidDataException("Array exceeds maximum count.");
            _budget.Take(array.Length);
            _w.Write(array.Length);
            for (int i = 0; i < array.Length; i++) writeItem(this, array[i]);
        }
    }

    public sealed class BinarySaveReader
    {
        static readonly UTF8Encoding StrictUtf8 = new UTF8Encoding(false, true);
        readonly BinaryReader _r;
        readonly DecodeBudget _budget;

        public BinarySaveReader(BinaryReader reader, DecodeBudget budget = null)
        {
            _r = reader ?? throw new ArgumentNullException(nameof(reader));
            _budget = budget ?? new DecodeBudget();
        }

        public int ReadInt() => _r.ReadInt32();
        public long ReadLong() => _r.ReadInt64();
        public float ReadFloat()
        {
            float v = _r.ReadSingle();
            if (float.IsNaN(v) || float.IsInfinity(v)) throw new InvalidDataException("Invalid non-finite float in save.");
            return v;
        }
        public ushort ReadUShort() => _r.ReadUInt16();
        public byte ReadByte() => _r.ReadByte();

        // Rejects any marker other than 0 or 1 so corrupted data cannot sneak through as 'true'.
        public bool ReadBool()
        {
            byte v = _r.ReadByte();
            if (v > 1) throw new InvalidDataException($"Invalid boolean byte {v}.");
            return v == 1;
        }

        public TEnum ReadEnum<TEnum>() where TEnum : struct, Enum
        {
            int raw = _r.ReadInt32();
            var value = (TEnum)Enum.ToObject(typeof(TEnum), raw);
            if (Convert.ToInt32(value) != raw || !Enum.IsDefined(typeof(TEnum), value))
                throw new InvalidDataException($"Invalid enum raw value {raw} for {typeof(TEnum).Name}.");
            return value;
        }

        public string ReadString(int maxUtf8Bytes = 4096)
        {
            int n = _r.ReadInt32();
            if (n == -1) return null;
            if (n < 0 || n > maxUtf8Bytes) throw new InvalidDataException("Invalid string length.");
            _budget.Take(n);
            var bytes = _r.ReadBytes(n);
            if (bytes.Length != n) throw new EndOfStreamException();
            return StrictUtf8.GetString(bytes);
        }

        public byte[] ReadBytes(int maxLength = 1_048_576)
        {
            int n = _r.ReadInt32();
            if (n == -1) return null;
            if (n < 0 || n > maxLength) throw new InvalidDataException("Invalid byte array length.");
            _budget.Take(n);
            var bytes = _r.ReadBytes(n);
            if (bytes.Length != n) throw new EndOfStreamException();
            return bytes;
        }

        public T[] ReadArray<T>(Func<BinarySaveReader, T> readItem, int maxLength = 1_048_576)
        {
            int n = _r.ReadInt32();
            if (n == -1) return null;
            if (n < 0 || n > maxLength) throw new InvalidDataException("Invalid array length.");
            _budget.Take(n);
            var result = new T[n];
            for (int i = 0; i < n; i++) result[i] = readItem(this);
            return result;
        }
    }

    /// <summary>
    /// 44-byte tamper-proof envelope:
    /// [0..4 Magic] [4..8 Version] [8..12 PayloadLength] [12..44 SHA-256(Payload)] [44.. Payload]
    /// </summary>
    public static class BinarySaveEnvelope
    {
        public const int HeaderBytes = 44;
        public const int DefaultMagic = 0x314D4547; // "GEM1" little-endian
        public const int MaxFileBytes = 128 * 1024 * 1024;

        sealed class BoundedPayloadStream : MemoryStream
        {
            void Reserve(int count)
            {
                if (count < 0 || Position + count > MaxFileBytes - HeaderBytes)
                    throw new InvalidDataException("Save payload exceeds maximum size.");
            }
            public override void Write(byte[] buffer, int offset, int count) { Reserve(count); base.Write(buffer, offset, count); }
            public override void WriteByte(byte value) { Reserve(1); base.WriteByte(value); }
        }

        public readonly struct HeaderInfo
        {
            public readonly int Magic;
            public readonly int Version;
            public readonly int PayloadLength;
            public readonly bool ChecksumValid;
            public HeaderInfo(int magic, int version, int payloadLength, bool checksumValid)
            { Magic = magic; Version = version; PayloadLength = payloadLength; ChecksumValid = checksumValid; }
        }

        public static byte[] Encode<T>(T data, int formatVersion, int magic = DefaultMagic) where T : IBinarySaveData
        {
            if (data == null) throw new ArgumentNullException(nameof(data));
            byte[] payload;
            using (var stream = new BoundedPayloadStream())
            {
                using (var bw = new BinaryWriter(stream, Encoding.UTF8, true))
                    data.WriteBinary(new BinarySaveWriter(bw), formatVersion);
                payload = stream.ToArray();
            }
            using (var file = new MemoryStream(HeaderBytes + payload.Length))
            using (var bw = new BinaryWriter(file))
            using (var sha = SHA256.Create())
            {
                bw.Write(magic);
                bw.Write(formatVersion);
                bw.Write(payload.Length);
                bw.Write(sha.ComputeHash(payload));
                bw.Write(payload);
                return file.ToArray();
            }
        }

        public static int Decode<T>(byte[] file, Func<T> factory, out T result, int currentVersion, int minSupportedVersion = 1, int magic = DefaultMagic)
            where T : IBinarySaveData
        {
            if (file == null || file.Length < HeaderBytes || file.Length > MaxFileBytes)
                throw new InvalidDataException("Invalid save file size.");

            using (var stream = new MemoryStream(file, false))
            using (var br = new BinaryReader(stream))
            using (var sha = SHA256.Create())
            {
                if (br.ReadInt32() != magic) throw new InvalidDataException("Magic header mismatch (not a valid save).");
                int version = br.ReadInt32();
                if (version < minSupportedVersion || version > currentVersion)
                    throw new InvalidDataException($"Unsupported save version {version} (supported {minSupportedVersion}..{currentVersion}).");

                int len = br.ReadInt32();
                if (len < 0 || len != file.Length - HeaderBytes)
                    throw new InvalidDataException("Payload length mismatch.");

                var expectedHash = br.ReadBytes(32);
                var payload = br.ReadBytes(len);
                if (!expectedHash.SequenceEqual(sha.ComputeHash(payload)))
                    throw new InvalidDataException("SHA-256 checksum mismatch (save file modified or corrupted).");

                result = factory();
                using (var dataStream = new MemoryStream(payload, false))
                using (var payloadReader = new BinaryReader(dataStream))
                {
                    result.ReadBinary(new BinarySaveReader(payloadReader), version);
                    if (dataStream.Position != dataStream.Length)
                        throw new InvalidDataException("Trailing unread bytes detected in save payload.");
                }
                return version;
            }
        }

        public static HeaderInfo Inspect(byte[] file)
        {
            if (file == null || file.Length < HeaderBytes)
                return new HeaderInfo(0, 0, 0, false);
            int magic = BitConverter.ToInt32(file, 0);
            int ver = BitConverter.ToInt32(file, 4);
            int len = BitConverter.ToInt32(file, 8);
            if (len < 0 || len != file.Length - HeaderBytes)
                return new HeaderInfo(magic, ver, len, false);
            using (var sha = SHA256.Create())
            {
                var actual = sha.ComputeHash(file, HeaderBytes, len);
                bool ok = true;
                for (int i = 0; i < 32; i++) if (file[12 + i] != actual[i]) { ok = false; break; }
                return new HeaderInfo(magic, ver, len, ok);
            }
        }
    }
}
