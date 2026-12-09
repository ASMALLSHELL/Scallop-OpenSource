using System;
using System.Linq;
using UnityEngine;

namespace Unity2DGems.PixelFishSwim
{
    /// <summary>
    /// Biological locomotion archetypes, hydrodynamic trait tables, and sprite-atlas orientation projection
    /// for 2D pixel fish silhouettes.
    /// </summary>
    public static class FishSwimProfiles
    {
        [Flags]
        public enum Habitat : byte
        {
            Lake = 1,
            Sea = 2,
            River = 4,
            All = Lake | Sea | River,
        }

        /// <summary>
        /// Real-world fish locomotion modes:
        /// - Cruise: carangiform steady cruiser (carp, snapper, mandarin fish)
        /// - Dart: pelagic burst-and-coast sprinter (tuna, mackerel, salmon)
        /// - Leisure: ornamental pond wanderer with frequent hovering (koi, goldfish, clownfish)
        /// - Eel: anguilliform full-body traveling S-wave (eels, loaches)
        /// - Glider: wide flat swimmer with low-frequency undulation (ray, flounder, pomfret)
        /// </summary>
        public enum SwimArchetype : byte
        {
            Cruise = 0,
            Dart = 1,
            Leisure = 2,
            Eel = 3,
            Glider = 4,
        }

        [Serializable]
        public readonly struct SwimTrait
        {
            public readonly float BurstSpeed;
            public readonly float GlideDrag;
            public readonly float TurnAgility;
            public readonly float WaveNumber;
            public readonly float WaveExponent;
            public readonly float TailAmplitude;
            public readonly float HoverChance;
            public readonly float MinBurst;
            public readonly float MaxBurst;
            public readonly float MinGlide;
            public readonly float MaxGlide;
            public readonly float DepthBias;

            public SwimTrait(
                float burstSpeed, float glideDrag, float turnAgility,
                float waveNumber, float waveExponent, float tailAmplitude,
                float hoverChance, float minBurst, float maxBurst,
                float minGlide, float maxGlide, float depthBias)
            {
                BurstSpeed = burstSpeed;
                GlideDrag = glideDrag;
                TurnAgility = turnAgility;
                WaveNumber = waveNumber;
                WaveExponent = waveExponent;
                TailAmplitude = tailAmplitude;
                HoverChance = hoverChance;
                MinBurst = minBurst;
                MaxBurst = maxBurst;
                MinGlide = minGlide;
                MaxGlide = maxGlide;
                DepthBias = depthBias;
            }
        }

        public static readonly SwimTrait[] ArchetypeTraits =
        {
            // Cruise: carp, snapper, catfish
            new SwimTrait(1.15f, 1.32f, 2.05f, 4.0f, 1.65f, 0.165f, 0.26f, 0.45f, 0.72f, 1.05f, 1.95f, 0.40f),
            // Dart: tuna, mackerel, salmon
            new SwimTrait(1.48f, 1.02f, 1.75f, 3.6f, 1.85f, 0.175f, 0.12f, 0.42f, 0.68f, 1.30f, 2.30f, 0.46f),
            // Leisure: koi, goldfish, clownfish, angelfish
            new SwimTrait(0.82f, 1.52f, 2.30f, 4.3f, 1.50f, 0.145f, 0.36f, 0.48f, 0.76f, 0.95f, 1.80f, 0.32f),
            // Eel: sinuous full-body anguilliform S-wave
            new SwimTrait(0.94f, 0.85f, 1.90f, 6.4f, 1.15f, 0.195f, 0.08f, 0.65f, 1.10f, 0.85f, 1.50f, 0.54f),
            // Glider: ray, flounder, pomfret
            new SwimTrait(0.74f, 0.95f, 1.50f, 4.6f, 1.35f, 0.125f, 0.22f, 0.60f, 0.95f, 1.25f, 2.20f, 0.58f),
        };

        /// <summary>
        /// Describes one species cell inside a uniform tile atlas (supports diagonally drawn pixel fish icons!).
        /// </summary>
        public readonly struct Profile
        {
            public readonly string SpeciesKey;
            public readonly Habitat Habitats;
            public readonly SwimArchetype Archetype;
            public readonly int AtlasSlot;
            public readonly Vector2 HeadAxis;
            public readonly Vector2 DorsalAxis;
            public readonly Vector2 WorldSize;
            public readonly Vector2 SourceSize;
            readonly Vector2 _sourceCenter;

            public SwimTrait Trait => ArchetypeTraits[(int)Archetype];

            /// <param name="headTiltDegrees">
            /// Orientation angle in degrees of the nose inside the source sprite tile
            /// (e.g., 0 = pointing left, 45 = classic diagonal RPG icon pointing bottom-left, 180 = pointing right).
            /// </param>
            public Profile(
                string key,
                Habitat habitats,
                int atlasSlot,
                float headTiltDegrees,
                Vector2 sourceCenter,
                Vector2 sourceSize,
                float worldLength,
                SwimArchetype archetype = SwimArchetype.Cruise)
            {
                SpeciesKey = key;
                Habitats = habitats;
                AtlasSlot = atlasSlot;
                Archetype = archetype;
                float rad = headTiltDegrees * Mathf.Deg2Rad;
                HeadAxis = new Vector2(-Mathf.Cos(rad), -Mathf.Sin(rad));
                DorsalAxis = new Vector2(HeadAxis.y, -HeadAxis.x);
                _sourceCenter = sourceCenter;
                SourceSize = sourceSize;
                WorldSize = new Vector2(worldLength, worldLength * sourceSize.y / Mathf.Max(0.001f, sourceSize.x));
            }

            /// <summary>Projects normalized fish-local UV (x: 0=tail..1=nose, y: 0=ventral..1=dorsal) into sprite tile UV space.</summary>
            public Vector2 Project(Vector2 uv)
            {
                var local = Vector2.Scale(uv - Vector2.one * 0.5f, SourceSize);
                return _sourceCenter + HeadAxis * local.x + DorsalAxis * local.y;
            }

            /// <summary>Signed distance along DorsalAxis from the fish's central spine in source UV space (used for 360-deg symmetry).</summary>
            public float SignedLateral(float uvY) => (uvY - 0.5f) * SourceSize.y;
        }

        /// <summary>
        /// Ready-to-use default profile set showcasing all 5 locomotion archetypes across lakes, rivers, and coastal seas.
        /// Replace or pass your own Profile[] matching your pixel fish silhouette atlas.
        /// </summary>
        public static readonly Profile[] DefaultProfiles =
        {
            new Profile("carp",      Habitat.Lake | Habitat.River, 0, 42f, new Vector2(0.50f, 0.47f), new Vector2(1.26f, 0.82f), 1.02f, SwimArchetype.Cruise),
            new Profile("koi",       Habitat.Lake,                 1, 35f, new Vector2(0.52f, 0.42f), new Vector2(1.21f, 0.91f), 1.05f, SwimArchetype.Leisure),
            new Profile("tuna",      Habitat.Sea,                  2, 39f, new Vector2(0.48f, 0.49f), new Vector2(1.28f, 0.83f), 1.16f, SwimArchetype.Dart),
            new Profile("eel",       Habitat.Lake | Habitat.Sea,   3, 25f, new Vector2(0.46f, 0.51f), new Vector2(1.27f, 1.12f), 1.12f, SwimArchetype.Eel),
            new Profile("ray",       Habitat.Sea,                  4, 48f, new Vector2(0.49f, 0.51f), new Vector2(1.32f, 1.24f), 1.14f, SwimArchetype.Glider),
            new Profile("salmon",    Habitat.River | Habitat.Sea,  5, 43f, new Vector2(0.51f, 0.48f), new Vector2(1.30f, 0.82f), 1.08f, SwimArchetype.Dart),
            new Profile("catfish",   Habitat.River,                6, 45f, new Vector2(0.50f, 0.47f), new Vector2(1.28f, 0.73f), 0.86f, SwimArchetype.Cruise),
            new Profile("goldfish",  Habitat.Lake,                 7, 32f, new Vector2(0.48f, 0.47f), new Vector2(1.18f, 1.25f), 0.78f, SwimArchetype.Leisure),
        };

        public static int[] FilterSlotsByWaterKind(Profile[] profiles, WaterBodyKind kind)
        {
            Habitat h = kind == WaterBodyKind.Sea ? Habitat.Sea
                      : kind == WaterBodyKind.River ? Habitat.River
                      : kind == WaterBodyKind.Lake ? Habitat.Lake
                      : 0;
            if (h == 0 || profiles == null || profiles.Length == 0) return Array.Empty<int>();
            return Enumerable.Range(0, profiles.Length)
                .Where(i => (profiles[i].Habitats & h) != 0)
                .OrderBy(i => profiles[i].WorldSize.x * profiles[i].WorldSize.y)
                .ToArray();
        }
    }
}
