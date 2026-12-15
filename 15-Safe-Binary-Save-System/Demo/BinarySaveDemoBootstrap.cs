using System;
using System.Diagnostics;
using System.IO;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace Unity2DGems.BinarySave.Demo
{
    public enum DemoWeather { Clear = 0, Rain = 1, Fog = 2 }

    [Serializable]
    public sealed class DemoTownSnapshot : IBinarySaveData
    {
        public const int CurrentVersion = 2;

        public long Tick;
        public long Gold;
        public DemoWeather Weather;
        public int MapWidth;
        public int MapHeight;
        public ushort[] TileCropIds;
        public ushort[] SoilNutrients; // 2 ushort values packed flat (N, P) per tile
        public float[] WorkerX;
        public float[] WorkerY;
        public string[] WorkerNames;
        public string TownTitle = "Scallop Harbor"; // Added in Version 2

        public void WriteBinary(BinarySaveWriter w, int version)
        {
            w.Write(Tick);
            w.Write(Gold);
            w.WriteEnum(Weather);
            w.Write(MapWidth);
            w.Write(MapHeight);
            w.WriteArray(TileCropIds, (bw, v) => bw.Write(v));
            w.WriteArray(SoilNutrients, (bw, v) => bw.Write(v));
            w.WriteArray(WorkerX, (bw, v) => bw.Write(v));
            w.WriteArray(WorkerY, (bw, v) => bw.Write(v));
            w.WriteArray(WorkerNames, (bw, s) => bw.WriteString(s));
            if (version >= 2)
                w.WriteString(TownTitle);
        }

        public void ReadBinary(BinarySaveReader r, int version)
        {
            Tick = r.ReadLong();
            Gold = r.ReadLong();
            Weather = r.ReadEnum<DemoWeather>();
            MapWidth = r.ReadInt();
            MapHeight = r.ReadInt();
            TileCropIds = r.ReadArray(br => br.ReadUShort());
            SoilNutrients = r.ReadArray(br => br.ReadUShort());
            WorkerX = r.ReadArray(br => br.ReadFloat());
            WorkerY = r.ReadArray(br => br.ReadFloat());
            WorkerNames = r.ReadArray(br => br.ReadString());
            TownTitle = version >= 2 ? r.ReadString() : "Legacy Town";
        }
    }

    public sealed class BinarySaveDemoBootstrap : MonoBehaviour
    {
        public string SaveFolderName = "Gem15BinaryDemo";
        public string SlotName = "town_slot_01";

        SafeBinaryStore<DemoTownSnapshot> _store;
        AsyncSaveCoordinator<DemoTownSnapshot> _coordinator;
        DemoTownSnapshot _liveWorld;

        public string SummaryReport { get; private set; } = "";

        void Start()
        {
            RunVerificationDemo(Path.Combine(Application.persistentDataPath, SaveFolderName));
        }

        void Update()
        {
            _coordinator?.Poll(loaded => _liveWorld = loaded.Data);
        }

        void OnDestroy()
        {
            _coordinator?.Dispose();
        }

        public static DemoTownSnapshot CreateSampleWorld(int seed, int width = 64, int height = 64, int workers = 24)
        {
            var rng = new System.Random(seed);
            int cells = width * height;
            var snap = new DemoTownSnapshot
            {
                Tick = 48200 + seed,
                Gold = 128500 + seed * 10,
                Weather = (DemoWeather)(seed % 3),
                MapWidth = width,
                MapHeight = height,
                TileCropIds = new ushort[cells],
                SoilNutrients = new ushort[cells * 2],
                WorkerX = new float[workers],
                WorkerY = new float[workers],
                WorkerNames = new string[workers],
                TownTitle = $"MirrorLake Stage {seed}"
            };
            for (int i = 0; i < cells; i++)
            {
                snap.TileCropIds[i] = (ushort)rng.Next(0, 18);
                snap.SoilNutrients[i * 2] = (ushort)rng.Next(200, 900);
                snap.SoilNutrients[i * 2 + 1] = (ushort)rng.Next(150, 850);
            }
            for (int i = 0; i < workers; i++)
            {
                snap.WorkerX[i] = (float)Math.Round(10f + (float)rng.NextDouble() * 44f, 2);
                snap.WorkerY[i] = (float)Math.Round(10f + (float)rng.NextDouble() * 44f, 2);
                snap.WorkerNames[i] = $"Worker_{i:D2}";
            }
            return snap;
        }

        public void RunVerificationDemo(string directory)
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
            Directory.CreateDirectory(directory);

            _store = new SafeBinaryStore<DemoTownSnapshot>(
                directory,
                DemoTownSnapshot.CurrentVersion,
                () => new DemoTownSnapshot(),
                validator: (s, ver) =>
                {
                    if (s.MapWidth <= 0 || s.MapHeight <= 0 || s.TileCropIds == null || s.TileCropIds.Length != s.MapWidth * s.MapHeight)
                        throw new InvalidDataException("Invalid town grid dimensions.");
                });

            _liveWorld = CreateSampleWorld(1);
            string jsonText = JsonUtility.ToJson(_liveWorld);
            int jsonBytes = System.Text.Encoding.UTF8.GetByteCount(jsonText);

            var sw = Stopwatch.StartNew();
            _store.Write(SlotName, _liveWorld);
            double writeGen1Ms = sw.Elapsed.TotalMilliseconds;

            // Write generation 2 so primary = stage 2 and .bak = stage 1
            var world2 = CreateSampleWorld(2);
            sw.Restart();
            _store.Write(SlotName, world2);
            double writeGen2Ms = sw.Elapsed.TotalMilliseconds;

            string primaryPath = _store.SlotPath(SlotName);
            byte[] primaryBytes = File.ReadAllBytes(primaryPath);
            var header = BinarySaveEnvelope.Inspect(primaryBytes);

            sw.Restart();
            var loadOk = _store.Load(SlotName);
            double loadMs = sw.Elapsed.TotalMilliseconds;

            // 1-Byte Tamper & Crash Simulation: flip 1 byte in payload -> auto fallback to .bak
            byte[] tampered = (byte[])primaryBytes.Clone();
            tampered[BinarySaveEnvelope.HeaderBytes + 4] ^= 0x55;
            File.WriteAllBytes(primaryPath, tampered);

            var recovered = _store.Load(SlotName);
            if (!recovered.UsedBackup || recovered.Data.Tick != _liveWorld.Tick)
                throw new InvalidDataException("Backup recovery check failed.");

            // Power-loss fault injection during BeforeCommit keeps healthy backup untouched
            var faultyStore = new SafeBinaryStore<DemoTownSnapshot>(
                directory, DemoTownSnapshot.CurrentVersion, () => new DemoTownSnapshot(),
                faultInjection: st => { if (st == SaveStage.BeforeCommit) throw new IOException("Simulated power loss"); });
            bool faultCaught = false;
            try { faultyStore.Write(SlotName, CreateSampleWorld(3)); }
            catch (IOException) { faultCaught = true; }
            var postCrash = _store.Load(SlotName);

            _coordinator = new AsyncSaveCoordinator<DemoTownSnapshot>(_store);
            _coordinator.RequestSave("async_slot", () => CreateSampleWorld(4));
            while (_coordinator.Busy) { _coordinator.Poll(); System.Threading.Thread.Sleep(1); }

            SummaryReport = $"PASS JsonBytes={jsonBytes} BinBytes={primaryBytes.Length} HeaderOK={header.ChecksumValid} " +
                            $"Write1Ms={writeGen1Ms:F2} Write2Ms={writeGen2Ms:F2} LoadMs={loadMs:F2} " +
                            $"BakRecovered={recovered.UsedBackup} CrashSafe={faultCaught && postCrash.Data.Tick == _liveWorld.Tick} " +
                            $"AsyncCapMs={_coordinator.LastCaptureMs:F2} AsyncBgMs={_coordinator.LastWorkerMs:F2}";
            Debug.Log("[Gem15Demo] " + SummaryReport);
        }
    }
}
