using System;
using System.IO;

namespace Unity2DGems.BinarySave
{
    public enum SaveStage
    {
        BeforeWrite,
        AfterWrite,
        AfterFlush,
        AfterVerify,
        BeforeCommit,
        AfterCommit
    }

    public sealed class BinaryLoadResult<T>
    {
        public T Data;
        public string SourcePath;
        public int FormatVersion;
        public int FileBytes;
        public bool UsedBackup;
    }

    /// <summary>
    /// Crash-proof binary save repository:
    /// Write .tmp -> Flush(true) to disk -> Read-back verify -> Preserve healthy .bak -> Atomic File.Replace.
    /// Never overwrites a healthy backup with a corrupt primary file.
    /// </summary>
    public sealed class SafeBinaryStore<T> where T : IBinarySaveData
    {
        readonly string _root;
        readonly int _magic;
        readonly int _formatVersion;
        readonly int _minSupportedVersion;
        readonly string _extension;
        readonly Func<T> _factory;
        readonly Action<T, int> _validator;
        readonly Action<SaveStage> _faultInjection;

        public SafeBinaryStore(
            string directory,
            int formatVersion,
            Func<T> factory,
            Action<T, int> validator = null,
            int magic = BinarySaveEnvelope.DefaultMagic,
            int minSupportedVersion = 1,
            string extension = ".bin",
            Action<SaveStage> faultInjection = null)
        {
            _root = Path.GetFullPath(directory);
            _formatVersion = formatVersion;
            _factory = factory ?? throw new ArgumentNullException(nameof(factory));
            _validator = validator;
            _magic = magic;
            _minSupportedVersion = minSupportedVersion;
            _extension = extension;
            _faultInjection = faultInjection;
        }

        public string SlotPath(string slot)
        {
            if (string.IsNullOrEmpty(slot) || slot.Length > 48)
                throw new ArgumentException("Save slot name must be 1..48 ASCII chars.");
            foreach (char c in slot)
            {
                bool ok = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') ||
                          (c >= '0' && c <= '9') || c == '-' || c == '_';
                if (!ok) throw new ArgumentException("Save slot may only contain ASCII letters, digits, '-' or '_'.");
            }
            return Path.Combine(_root, slot + _extension);
        }

        static byte[] ReadBounded(string path)
        {
            using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                if (f.Length < BinarySaveEnvelope.HeaderBytes || f.Length > BinarySaveEnvelope.MaxFileBytes)
                    throw new InvalidDataException("Invalid save file size.");
                var data = new byte[(int)f.Length];
                int done = 0;
                while (done < data.Length)
                {
                    int n = f.Read(data, done, data.Length - done);
                    if (n == 0) throw new EndOfStreamException();
                    done += n;
                }
                return data;
            }
        }

        static bool IsDataFailure(Exception ex) =>
            ex is InvalidDataException || ex is IOException || ex is ArgumentException || ex is InvalidOperationException;

        T DecodeAndValidate(byte[] bytes, out int version)
        {
            version = BinarySaveEnvelope.Decode(bytes, _factory, out T data, _formatVersion, _minSupportedVersion, _magic);
            _validator?.Invoke(data, version);
            return data;
        }

        void Stage(SaveStage stage) => _faultInjection?.Invoke(stage);

        void PreservePreUpgradeArchive(string source, string destination)
        {
            byte[] original = ReadBounded(source);
            int ver = BitConverter.ToInt32(original, 4);
            if (ver >= _formatVersion) return;
            if (File.Exists(destination)) { DecodeAndValidate(ReadBounded(destination), out _); return; }

            string tmp = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var f = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                { f.Write(original, 0, original.Length); f.Flush(true); }
                File.Move(tmp, destination);
            }
            finally { if (File.Exists(tmp)) File.Delete(tmp); }
        }

        public void Write(string slot, T snapshot)
        {
            if (snapshot == null) throw new ArgumentNullException(nameof(snapshot));
            string path = SlotPath(slot);
            Directory.CreateDirectory(_root);

            using (var slotLock = new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
            {
                string tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    Stage(SaveStage.BeforeWrite);
                    byte[] encoded = BinarySaveEnvelope.Encode(snapshot, _formatVersion, _magic);
                    DecodeAndValidate(encoded, out _);

                    using (var f = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        f.Write(encoded, 0, encoded.Length);
                        Stage(SaveStage.AfterWrite);
                        f.Flush(true);
                        Stage(SaveStage.AfterFlush);
                    }

                    // Mandatory read-back verification from disk before touching the active slot.
                    DecodeAndValidate(ReadBounded(tmp), out _);
                    Stage(SaveStage.AfterVerify);

                    bool healthyPrimary = File.Exists(path);
                    if (healthyPrimary)
                    {
                        try { DecodeAndValidate(ReadBounded(path), out _); }
                        catch (Exception ex) when (IsDataFailure(ex))
                        {
                            // Preserve the healthy .bak if the primary has already been corrupted on disk.
                            DecodeAndValidate(ReadBounded(path + ".bak"), out _);
                            healthyPrimary = false;
                        }
                    }

                    Stage(SaveStage.BeforeCommit);
                    if (File.Exists(path))
                        PreservePreUpgradeArchive(healthyPrimary ? path : path + ".bak", path + ".pre-v" + _formatVersion + ".bak");

                    if (File.Exists(path))
                        File.Replace(tmp, path, healthyPrimary ? path + ".bak" : null, true);
                    else
                        File.Move(tmp, path);

                    Stage(SaveStage.AfterCommit);
                }
                finally { if (File.Exists(tmp)) File.Delete(tmp); }
            }
        }

        public BinaryLoadResult<T> Load(string slot, bool allowBackup = true)
        {
            string path = SlotPath(slot);
            try
            {
                byte[] bytes = ReadBounded(path);
                T data = DecodeAndValidate(bytes, out int ver);
                return new BinaryLoadResult<T> { Data = data, SourcePath = path, FormatVersion = ver, FileBytes = bytes.Length, UsedBackup = false };
            }
            catch (Exception primaryEx) when (IsDataFailure(primaryEx))
            {
                if (!allowBackup) throw;
                try
                {
                    string bak = path + ".bak";
                    byte[] bytes = ReadBounded(bak);
                    T data = DecodeAndValidate(bytes, out int ver);
                    return new BinaryLoadResult<T> { Data = data, SourcePath = bak, FormatVersion = ver, FileBytes = bytes.Length, UsedBackup = true };
                }
                catch (Exception backupEx)
                {
                    throw new InvalidDataException("Primary and backup saves could not be loaded.", new AggregateException(primaryEx, backupEx));
                }
            }
        }
    }
}
