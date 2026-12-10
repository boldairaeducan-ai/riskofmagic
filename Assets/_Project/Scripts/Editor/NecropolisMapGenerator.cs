using System;
using System.Collections.Generic;
using System.Linq;
using RiskOfMagic.Maps;
using RiskOfMagic.Run;
using RiskOfMagic.Run.Secrets;
using Unity.AI.Navigation;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;
using Random = System.Random;

namespace RiskOfMagic.Editor
{
    /// <summary>
    /// Map_Necropolis: an open-air circular hall holding a two-tier ziggurat, ringed by a vaulted corridor that leads to
    /// six side rooms (spawn vestibule + five teleporter rooms). High walkways (pillar ring, bridges to wall balconies)
    /// cross above the ziggurat. Cursed skulls (SkullRitual) summon the Lich King on its summit.
    /// Built from generated box meshes with world-scaled UVs and procedural stone textures, plus pack props.
    /// Angles are degrees from +x toward +z (90 = north).
    /// </summary>
    internal static class NecropolisMapGenerator
    {
        private const string SceneName = "Map_Necropolis";
        private const string AssetFolder = "Assets/_Project/Scenes/Maps/Necropolis";
        private const string MeshAssetPath = AssetFolder + "/Map_Necropolis_Meshes.asset";

        /// <summary>Tuning (Configs/Maps/NecropolisMapSettings.asset, window Tools → Risk of Magic → Maps → Map Generators).</summary>
        private static NecropolisMapSettings S => settings != null ? settings : settings = NecropolisMapSettings.Load();
        private static NecropolisMapSettings settings;

        // Hall and ring corridor.
        private const float HallWallThickness = 2f, OuterWallThickness = 2f;
        private static float HallRadius => S.hallRadius;
        private static float HallWallHeight => Mathf.Max(S.hallWallHeight, CeilingY + 2f);
        private static float CorridorInner => HallRadius + HallWallThickness;
        private static float CorridorOuter => CorridorInner + S.corridorWidth;
        private static float CeilingY => S.corridorCeiling;
        private static float HallOpeningHalfAngle => S.hallOpeningWidth * 0.5f / HallRadius * Mathf.Rad2Deg;
        private static float[] HallOpenings => Spread(0f, S.hallOpenings);

        // Side rooms behind the corridor's outer wall.
        private static float RoomStart => CorridorOuter + OuterWallThickness;
        private static float RoomDepth => S.roomDepth;
        private static float RoomHalfWidth => S.roomWidth * 0.5f;
        private static float RoomHeight => Mathf.Max(S.roomHeight, DoorHeight + 1f);
        private static float DoorHalfAngle => S.doorWidth * 0.5f / CorridorOuter * Mathf.Rad2Deg;
        private static float DoorHeight => Mathf.Min(S.doorHeight, CeilingY - 0.5f);
        private static float SpawnRoomAngle => S.spawnRoomAngle;
        /// <summary>Teleporter rooms, evenly spaced with the vestibule (5 rooms: every 60° from the vestibule).</summary>
        private static float[] TeleporterRooms
        {
            get
            {
                int n = S.teleporterRooms;
                var angles = new float[n];
                for (int i = 0; i < n; i++)
                    angles[i] = Mathf.Repeat(SpawnRoomAngle + (i + 1) * 360f / (n + 1), 360f);
                return angles;
            }
        }

        // Ziggurat.
        private static float Tier1Half => S.tier1Half;
        private static float Tier1Top => S.tier1Top;
        // Deck layout from the center: tier 2, its ramps, the pillars (outer edge at most on the tier 1 edge).
        private static float Tier2Half => Mathf.Max(5f, Mathf.Min(S.tier2Half, Tier1Half - S.tier2RampWidth - S.pillarWidth));
        private static float SummitY => Mathf.Max(S.summitHeight, Tier1Top + 4f);
        private static float PillarHalf => S.pillarWidth * 0.5f;
        private static float PillarOffset => Mathf.Clamp(S.pillarOffset, Tier2Half + S.tier2RampWidth + PillarHalf, Mathf.Max(Tier1Half - PillarHalf, Tier2Half + S.tier2RampWidth + PillarHalf));
        private static float BalconyY => S.balconyHeight;
        private static float BalconyRadius => Mathf.Min(S.balconyRadius, HallRadius - 3f);
        private static float BalconyHalfWidth => S.balconyWidth * 0.5f;
        /// <summary>Balconies sit on the diagonals (their bridges start at the pillars), opposite ones first.</summary>
        private static float[] Balconies => new[] { 45f, 225f, 135f, 315f }.Take(S.balconies).ToArray();

        private static float[] Spread(float start, int count)
        {
            var angles = new float[count];
            for (int i = 0; i < count; i++)
                angles[i] = start + i * 360f / count;
            return angles;
        }

        /// <summary>Generates Map_Necropolis with the current settings (no confirmation); returns the scene path.</summary>
        internal static string Generate()
        {
            settings = null; // reload the asset
            return MapTools.CreateMapScene(Spec());
        }

        internal static MapTools.MapSpec Spec() => new()
        {
            SceneName = SceneName,
            Scale = NecropolisMapSettings.Load().mapScale,
            BoundsCenter = new Vector3(0f, Mathf.Max(30f, SummitY + 10f) * 0.5f - 2f, 0f),
            BoundsSize = new Vector3((RoomStart + RoomDepth + 6f) * 2f, Mathf.Max(30f, SummitY + 10f), (RoomStart + RoomDepth + 6f) * 2f),
            // Vestibule + three stretches of the ring corridor (facing the hall through its openings).
            PlayerSpawnSites =
            {
                new MapTools.SpawnSite(Polar(RoomStart + RoomDepth - 8f, SpawnRoomAngle), 0f),
                CorridorSpawn(0f),
                CorridorSpawn(180f),
                CorridorSpawn(120f)
            },
            BuildLevel = Build,
            Atmosphere = _ => Atmosphere()
        };

        /// <summary>Mid-corridor at this angle, the row of players tangent to the ring, looking toward the hall.</summary>
        private static MapTools.SpawnSite CorridorSpawn(float angle)
            => new(Polar((CorridorInner + CorridorOuter) * 0.5f, angle), YawFacing(angle) + 180f);

        // ================================================================ Build

        private static Materials mat;
        private static readonly Dictionary<Vector3, Mesh> boxMeshes = new();
        private static Object meshContainer;

        private sealed class Materials
        {
            public Material Wall, Floor, Dark, Trim, Ziggurat, Bone, Metal, Flame, Rune;
        }

        private static void Build(Transform level)
        {
            var rng = new Random(S.seed);
            Kit.Reset();
            PrepareMeshAsset();
            mat = CreateMaterials();

            var walkable = Group(level, "Walkable");
            Floors(walkable);
            var blocking = Group(level, "Architecture");
            NotWalkable(blocking.gameObject);
            HallWall(blocking);
            Corridor(blocking, rng);
            foreach (float angle in TeleporterRooms)
                Room(level, blocking, angle, rng, spawnRoom: false);
            Room(level, blocking, SpawnRoomAngle, rng, spawnRoom: true);

            Ziggurat(level, walkable, rng);
            HallDressing(level, rng);
            Lights(level);
            Spots(level);
            Secret(level);
            Ritual(level);
            AssetDatabase.SaveAssets();
        }

        // ================================================================ Floors

        private static void Floors(Transform walkable)
        {
            // Hall + corridor: one disk; rooms: slightly lower boxes (no z-fighting where they overlap).
            var disk = new GameObject("Floor_HallCorridor");
            disk.transform.SetParent(walkable, false);
            var mesh = DiskMesh(CorridorOuter + 3f, 128, 6f);
            disk.AddComponent<MeshFilter>().sharedMesh = mesh;
            disk.AddComponent<MeshRenderer>().sharedMaterial = mat.Floor;
            disk.AddComponent<MeshCollider>().sharedMesh = mesh;
            // Inlaid ring around the ziggurat (purely visual band).
            foreach (float angle in TeleporterRooms)
                RoomBox(walkable, "Floor_Room", angle, CorridorOuter - 2f, RoomStart + RoomDepth + 2f, -RoomHalfWidth - 2f, RoomHalfWidth + 2f, -1f, -0.02f, mat.Floor);
            RoomBox(walkable, "Floor_Room", SpawnRoomAngle, CorridorOuter - 2f, RoomStart + RoomDepth + 2f, -RoomHalfWidth - 2f, RoomHalfWidth + 2f, -1f, -0.02f, mat.Floor);
        }

        // ================================================================ Hall wall

        private static void HallWall(Transform parent)
        {
            var root = Group(parent, "HallWall");
            const int segments = 120;
            float step = 360f / segments;
            float r = HallRadius + HallWallThickness * 0.5f;
            float width = 2f * (HallRadius + HallWallThickness) * Mathf.Tan(step * 0.5f * Mathf.Deg2Rad) + 0.15f;
            for (int i = 0; i < segments; i++)
            {
                float a = (i + 0.5f) * step;
                bool opening = NearAny(a, HallOpenings, HallOpeningHalfAngle);
                float bottom = opening ? CeilingY : 0f;
                Box(root, opening ? "Lintel" : "Wall", Polar(r, a, (bottom + HallWallHeight) * 0.5f), new Vector3(width, HallWallHeight - bottom, HallWallThickness),
                    mat.Wall, YawFacing(a));
                // Crenellation every other segment.
                if (i % 2 == 0)
                    Box(root, "Merlon", Polar(r, a, HallWallHeight + 0.9f), new Vector3(width, 1.8f, HallWallThickness), mat.Wall, YawFacing(a));
            }
            // Buttresses inside the hall (skipping openings and the balcony ramps).
            for (float a = 7.5f; a < 360f; a += 15f)
            {
                if (NearAny(a, HallOpenings, 9f) || InBalconyRamp(a))
                    continue;
                Box(root, "Buttress", Polar(HallRadius - 0.8f, a, HallWallHeight * 0.5f), new Vector3(2.2f, HallWallHeight, 1.8f), mat.Trim, YawFacing(a));
            }
            // Opening frames: thick jambs and a skull keystone.
            foreach (float a in HallOpenings)
                foreach (float side in new[] { -1f, 1f })
                    Box(root, "Jamb", Polar(HallRadius - 0.6f, a + side * (HallOpeningHalfAngle + 0.6f), CeilingY * 0.5f + 0.5f), new Vector3(2.4f, CeilingY + 1f, 3f), mat.Trim, YawFacing(a));
        }

        // ================================================================ Corridor

        private static void Corridor(Transform parent, Random rng)
        {
            var root = Group(parent, "Corridor");
            const int segments = 120;
            float step = 360f / segments;
            float r = CorridorOuter + OuterWallThickness * 0.5f;
            float width = 2f * (CorridorOuter + OuterWallThickness) * Mathf.Tan(step * 0.5f * Mathf.Deg2Rad) + 0.15f;
            var rooms = new List<float>(TeleporterRooms) { SpawnRoomAngle };
            for (int i = 0; i < segments; i++)
            {
                float a = (i + 0.5f) * step;
                bool door = NearAny(a, rooms, DoorHalfAngle);
                float bottom = door ? DoorHeight : 0f;
                Box(root, door ? "DoorLintel" : "OuterWall", Polar(r, a, (bottom + CeilingY + 1f) * 0.5f), new Vector3(width, CeilingY + 1f - bottom, OuterWallThickness),
                    mat.Wall, YawFacing(a));
            }

            // Vault: double-sided ring at the ceiling.
            var ceiling = new GameObject("Ceiling");
            ceiling.transform.SetParent(root, false);
            var mesh = AnnulusMesh(HallRadius + 0.5f, CorridorOuter + OuterWallThickness, CeilingY, CeilingY + 1f, 128, 6f);
            ceiling.AddComponent<MeshFilter>().sharedMesh = mesh;
            ceiling.AddComponent<MeshRenderer>().sharedMaterial = mat.Dark;
            ceiling.AddComponent<MeshCollider>().sharedMesh = mesh;

            // Transverse arches (ribs) every 10 degrees: pilasters on both walls + a rib under the vault.
            for (float a = 5f; a < 360f; a += 10f)
            {
                if (NearAny(a, HallOpenings, HallOpeningHalfAngle + 2f) || NearAny(a, rooms, DoorHalfAngle + 2f))
                    continue;
                Box(root, "Pilaster", Polar(CorridorInner + 0.5f, a, CeilingY * 0.5f), new Vector3(1.6f, CeilingY, 1f), mat.Trim, YawFacing(a));
                Box(root, "Pilaster", Polar(CorridorOuter - 0.5f, a, CeilingY * 0.5f), new Vector3(1.6f, CeilingY, 1f), mat.Trim, YawFacing(a));
                Box(root, "Rib", Polar((CorridorInner + CorridorOuter) * 0.5f, a, CeilingY - 0.6f), new Vector3(1.6f, 1.2f, CorridorOuter - CorridorInner), mat.Trim, YawFacing(a));
            }

            // Burial niches along the outer wall: low shelves with bones and sarcophagi against the wall.
            for (float a = 12f; a < 360f; a += 24f)
            {
                if (NearAny(a, rooms, DoorHalfAngle + 3f))
                    continue;
                Sarcophagus(root, Polar(CorridorOuter - 1.6f, a), YawFacing(a) + 90f, rng);
            }

            // Collapsed vault: one stretch of the ring is blocked by rubble (or none).
            if (S.corridorCollapse)
                Variants(parent.parent, "CorridorCollapse", true,
                    option => Rubble(option, 60f, rng),
                    option => Rubble(option, 240f, rng));
        }

        private static void Rubble(Transform parent, float angle, Random rng)
        {
            NotWalkable(parent.gameObject);
            float mid = (CorridorInner + CorridorOuter) * 0.5f;
            Box(parent, "FallenSlab", Polar(mid, angle, 2.5f), new Vector3(4f, 5f, CorridorOuter - CorridorInner + 1f), mat.Dark, YawFacing(angle) + 8f);
            for (int i = 0; i < S.rocksPerCollapse; i++)
            {
                float lateral = Range(rng, -6f, 6f) * S.corridorWidth / 14f;
                var p = Polar(mid + lateral, angle + Range(rng, -3f, 3f));
                Prop(parent, Kit.Rock, p, Range(rng, 0f, 360f), Range(rng, 2.5f, 5f));
            }
        }

        // ================================================================ Side rooms

        private static void Room(Transform level, Transform blocking, float angle, Random rng, bool spawnRoom)
        {
            string name = spawnRoom ? "Room_Vestibule" : $"Room_{Mathf.RoundToInt(angle)}";
            var root = Group(blocking, name);
            float back = RoomStart + RoomDepth;
            // Side walls, back wall, front wall above the door, ceiling.
            RoomBox(root, "SideWall", angle, CorridorOuter - 1f, back + 2f, -RoomHalfWidth - 2f, -RoomHalfWidth, 0f, RoomHeight + 1f, mat.Wall);
            RoomBox(root, "SideWall", angle, CorridorOuter - 1f, back + 2f, RoomHalfWidth, RoomHalfWidth + 2f, 0f, RoomHeight + 1f, mat.Wall);
            RoomBox(root, "BackWall", angle, back, back + 2f, -RoomHalfWidth - 2f, RoomHalfWidth + 2f, 0f, RoomHeight + 1f, mat.Wall);
            RoomBox(root, "FrontWall", angle, CorridorOuter, RoomStart, -RoomHalfWidth - 2f, RoomHalfWidth + 2f, DoorHeight, RoomHeight + 1f, mat.Wall);
            RoomBox(root, "Ceiling", angle, CorridorOuter, back + 2f, -RoomHalfWidth - 2f, RoomHalfWidth + 2f, RoomHeight, RoomHeight + 1f, mat.Dark);
            // Wall pilasters and ceiling beams.
            for (int i = 0; i < 3; i++)
            {
                float u = RoomStart + RoomDepth * (0.19f + i * 0.31f);
                foreach (float s in new[] { -1f, 1f })
                    RoomBox(root, "Pilaster", angle, u - 0.8f, u + 0.8f, s * RoomHalfWidth - (s > 0 ? 1f : 0f), s * RoomHalfWidth + (s > 0 ? 0f : 1f), 0f, RoomHeight, mat.Trim);
                RoomBox(root, "Beam", angle, u - 0.8f, u + 0.8f, -RoomHalfWidth, RoomHalfWidth, RoomHeight - 1.2f, RoomHeight, mat.Trim);
            }

            var props = Group(level, name + "_Props");
            NotWalkable(props.gameObject);
            Vector3 Local(float u, float v, float y = 0f) => Polar(u, angle) + Polar(v, angle + 90f) + Vector3.up * y;
            float W(float v) => v * RoomHalfWidth / 16f; // lateral offsets designed for a 32 m wide room
            float center = RoomStart + RoomDepth * 0.5f;
            if (spawnRoom)
            {
                // Vestibule: entrance gate on the back wall, two guardian statues (columns) and old campfire.
                RoomBox(props, "Gate", angle, back - 0.6f, back, -W(5f), W(5f), 0f, Mathf.Min(9f, RoomHeight - 2f), mat.Dark);
                RoomBox(props, "GateArch", angle, back - 1.2f, back, -W(6.5f), W(6.5f), Mathf.Min(9f, RoomHeight - 2f), Mathf.Min(10.5f, RoomHeight - 0.5f), mat.Trim);
                foreach (float s in new[] { -1f, 1f })
                {
                    Prop(props, Kit.Statue, Local(back - 3f, s * W(8f)), YawFacing(angle), 7f);
                    Prop(props, Kit.Statue, Local(RoomStart + 6f, s * W(9f)), YawFacing(angle), 7f);
                }
                Prop(props, Kit.Campfire, Local(back - 6f, -W(10f)), Range(rng, 0f, 360f), 0.8f);
                return;
            }

            switch (Array.IndexOf(TeleporterRooms, angle) % 4)
            {
                case 0: // Hypostyle: grid of columns around a clear center.
                    foreach (float u in new[] { RoomStart + 6f, back - 8f })
                        foreach (float v in new[] { -W(10f), -W(3.5f), W(3.5f), W(10f) })
                            Prop(props, Kit.Column, Local(u, v), Range(rng, 0f, 360f), RoomHeight - 1.2f);
                    break;
                case 1: // Crypt: rows of sarcophagi along the side walls.
                    for (int i = 0; i < 4; i++)
                        foreach (float s in new[] { -1f, 1f })
                            Sarcophagus(props, Local(RoomStart + 5f + i * (RoomDepth - 11f) / 3f, s * W(12.5f)), YawFacing(angle), rng);
                    break;
                case 2: // Ossuary: bone piles and broken columns.
                    for (int i = 0; i < 6; i++)
                    {
                        var p = Local(Range(rng, RoomStart + 4f, back - 4f), Range(rng, -W(13f), W(13f)));
                        if (Vector3.Distance(p, Local(center, 0f)) < 9f)
                            continue;
                        BonePile(props, p, rng);
                    }
                    foreach (float s in new[] { -1f, 1f })
                        Prop(props, Kit.BrokenColumn, Local(RoomStart + 5f, s * W(12f)), Range(rng, 0f, 360f), Range(rng, 3f, 6f));
                    break;
                default: // Chapel: altar and benches facing the back wall.
                    RoomBox(props, "Altar", angle, back - 5f, back - 2.5f, -W(3f), W(3f), 0f, 1.2f, mat.Trim);
                    RoomBox(props, "AltarSlab", angle, back - 5.2f, back - 2.3f, -W(3.3f), W(3.3f), 1.2f, 1.5f, mat.Dark);
                    for (int i = 0; i < 3; i++)
                        foreach (float s in new[] { -1f, 1f })
                            RoomBox(props, "Bench", angle, RoomStart + 5f + i * 4f, RoomStart + 5.8f + i * 4f, s > 0 ? W(6f) : -W(12f), s > 0 ? W(12f) : -W(6f), 0f, 0.9f, mat.Dark);
                    break;
            }
            // Sarcophagus dais behind the teleporter (all teleporter rooms).
            RoomBox(props, "Dais", angle, back - 1.5f, back, -W(8f), W(8f), 0f, 1.2f, mat.Trim);
        }

        // ================================================================ Ziggurat

        private static void Ziggurat(Transform level, Transform walkable, Random rng)
        {
            var root = Group(walkable, "Ziggurat");
            // Tier 1 (11 m) and tier 2 (22 m), with darker trims.
            Box(root, "Tier1", new Vector3(0f, Tier1Top * 0.5f, 0f), new Vector3(Tier1Half * 2f, Tier1Top, Tier1Half * 2f), mat.Ziggurat);
            Box(root, "Tier2", new Vector3(0f, (Tier1Top + SummitY) * 0.5f, 0f), new Vector3(Tier2Half * 2f, SummitY - Tier1Top, Tier2Half * 2f), mat.Ziggurat);
            var trims = Group(level, "ZigguratTrims");
            NotWalkable(trims.gameObject);
            // Ledges just under each tier's edge (below the walkable surface, so the NavMesh edge stays walkable).
            foreach (var (half, y) in new[] { (Tier1Half, Tier1Top), (Tier2Half, SummitY) })
                Box(trims, "Band", new Vector3(0f, y - 1.1f, 0f),new Vector3(half * 2f + 0.6f, 1f, half * 2f + 0.6f), mat.Trim);
            // Vertical buttresses on tier 1 faces.
            for (int i = -2; i <= 2; i++)
                foreach (var (dir, yaw) in new[] { (Vector3.forward, 0f), (Vector3.back, 0f), (Vector3.right, 90f), (Vector3.left, 90f) })
                {
                    if (i == 0 || (dir == Vector3.back && i > 0) || (dir == Vector3.forward && i < 0))
                        continue; // the tier 1 ramps run along these halves
                    Box(trims, "Buttress", dir * (Tier1Half + 0.5f) + Vector3.Cross(Vector3.up, dir) * (i * Tier1Half * 0.35f) + Vector3.up * (Tier1Top * 0.5f),
                        new Vector3(1.6f, Tier1Top, 1f), mat.Trim, yaw);
                }

            // Tier 1 ramps hugging the south and north faces, landing on a podium at the face center.
            float rampWidth = S.tier1RampWidth;
            float rz = Tier1Half + rampWidth * 0.5f;
            Ramp(root, "Ramp_T1_South", new Vector3(Tier1Half + 4f, 0f, -rz), new Vector3(4f, Tier1Top, -rz), rampWidth, mat.Ziggurat);
            Box(root, "Landing_T1_South", new Vector3(0f, Tier1Top * 0.5f, -rz), new Vector3(8f, Tier1Top, rampWidth), mat.Ziggurat);
            Ramp(root, "Ramp_T1_North", new Vector3(-Tier1Half - 4f, 0f, rz), new Vector3(-4f, Tier1Top, rz), rampWidth, mat.Ziggurat);
            Box(root, "Landing_T1_North", new Vector3(0f, Tier1Top * 0.5f, rz), new Vector3(8f, Tier1Top, rampWidth), mat.Ziggurat);

            // Tier 2 ramps on the deck, along the east and west faces.
            float ramp2Width = S.tier2RampWidth;
            float rx = Tier2Half + ramp2Width * 0.5f;
            Ramp(root, "Ramp_T2_East", new Vector3(rx, Tier1Top, -Tier2Half - 2f), new Vector3(rx, SummitY, Tier2Half - 6f), ramp2Width, mat.Ziggurat);
            Box(root, "Landing_T2_East", new Vector3(rx, (Tier1Top + SummitY) * 0.5f, Tier2Half - 3f), new Vector3(ramp2Width, SummitY - Tier1Top, 6f), mat.Ziggurat);
            Ramp(root, "Ramp_T2_West", new Vector3(-rx, Tier1Top, Tier2Half + 2f), new Vector3(-rx, SummitY, -Tier2Half + 6f), ramp2Width, mat.Ziggurat);
            Box(root, "Landing_T2_West", new Vector3(-rx, (Tier1Top + SummitY) * 0.5f, -Tier2Half + 3f), new Vector3(ramp2Width, SummitY - Tier1Top, 6f), mat.Ziggurat);

            // Pillars on the deck corners, as high as the summit.
            for (int i = 0; i < 4; i++)
            {
                var c = Corner(i, PillarOffset);
                Box(root, "Pillar", new Vector3(c.x, (Tier1Top + SummitY) * 0.5f, c.z), new Vector3(PillarHalf * 2f, SummitY - Tier1Top, PillarHalf * 2f), mat.Ziggurat);
                Box(trims, "PillarCap", new Vector3(c.x, SummitY - 1.1f, c.z), new Vector3(PillarHalf * 2f + 0.6f, 1f, PillarHalf * 2f + 0.6f), mat.Trim);
            }

            // High walkways: summit corners -> pillars, pillar ring (two sides may be broken), pillars -> wall balconies.
            var bridges = Group(walkable, "Walkways");
            for (int i = 0; i < 4; i++)
            {
                var from = Corner(i, Tier2Half - 1f);
                var to = Corner(i, PillarOffset - PillarHalf + 0.5f);
                Bridge(bridges, "Bridge_SummitPillar", new Vector3(from.x, SummitY, from.z), new Vector3(to.x, SummitY, to.z), 3f);
            }
            float span = PillarOffset - PillarHalf + 0.3f;
            Bridge(bridges, "Bridge_RingEast", new Vector3(PillarOffset, SummitY, -span), new Vector3(PillarOffset, SummitY, span), 2.5f);
            Bridge(bridges, "Bridge_RingWest", new Vector3(-PillarOffset, SummitY, -span), new Vector3(-PillarOffset, SummitY, span), 2.5f);
            foreach (var (name, z) in new[] { ("North", PillarOffset), ("South", -PillarOffset) })
            {
                float side = z;
                if (!S.brokenBridges)
                {
                    Bridge(bridges, $"Bridge_Ring{name}", new Vector3(-span, SummitY, side), new Vector3(span, SummitY, side), 2.5f);
                    continue;
                }
                Variants(level, $"Bridge_Ring{name}", false,
                    option => Bridge(option, "Bridge", new Vector3(-span, SummitY, side), new Vector3(span, SummitY, side), 2.5f),
                    option =>
                    {
                        Bridge(option, "BridgeA", new Vector3(-span, SummitY, side), new Vector3(-3f, SummitY, side), 2.5f);
                        Bridge(option, "BridgeB", new Vector3(3.5f, SummitY, side), new Vector3(span, SummitY, side), 2.5f);
                    });
            }
            foreach (float a in Balconies)
            {
                var dir = Polar(1f, a);
                var from = dir * ((PillarOffset + PillarHalf - 1f) * Mathf.Sqrt(2f)) + Vector3.up * SummitY;
                var to = dir * (BalconyRadius - 3f) + Vector3.up * BalconyY;
                Ramp(bridges, "Bridge_Balcony", to, from, 3f, mat.Ziggurat);
                Balcony(level, walkable, a);
            }

            // Summit: dais with the ritual circle, four columns, braziers.
            var summit = Group(level, "Summit");
            NotWalkable(summit.gameObject);
            Box(walkable, "Summit_Dais", new Vector3(0f, SummitY + 0.15f, 0f), new Vector3(9f, 0.3f, 9f), mat.Trim);
            for (int i = 0; i < 4; i++)
                Prop(summit, Kit.Column, Corner(i, 9.5f) + Vector3.up * SummitY, 45f, 7f);
            var circle = Instantiate(summit, Kit.MagicCircle);
            if (circle != null)
            {
                circle.transform.position = new Vector3(0f, SummitY + 0.35f, 0f);
                circle.transform.localScale = Vector3.one * 2.5f;
            }
            foreach (var p in new[] { new Vector3(11f, 0f, 0f), new Vector3(-11f, 0f, 0f), new Vector3(0f, 0f, 11f), new Vector3(0f, 0f, -11f) })
                Brazier(summit, p + Vector3.up * SummitY, 16f);
        }

        private static void Balcony(Transform level, Transform walkable, float angle)
        {
            var root = Group(walkable, $"Balcony_{Mathf.RoundToInt(angle)}");
            // Platform jutting from the hall wall, with corbels below.
            // From 4.5 m inside the balcony radius into the wall, whatever the hall radius.
            Box(root, "Platform", Polar((BalconyRadius + HallRadius) * 0.5f - 1.5f, angle - BalconyShift, BalconyY - 0.5f), new Vector3(BalconyHalfWidth * 2f, 1f, HallRadius - BalconyRadius + 6f), mat.Trim, YawFacing(angle - BalconyShift));
            var deco = Group(level, $"Balcony_{Mathf.RoundToInt(angle)}_Deco");
            NotWalkable(deco.gameObject);
            foreach (float s in new[] { -1f, 1f })
                Box(deco, "Corbel", Polar(HallRadius - 0.6f, angle - BalconyShift + s * BalconyHalfAngle * 0.7f, BalconyY - 3.5f), new Vector3(1.2f, 5f, 1.2f), mat.Trim, YawFacing(angle));
            // Ramp along the wall, from the ground (counter-clockwise side) up to the balcony.
            // The platform (centered at angle - shift) ends at angle + RampTopAngle - 0.2.
            var from = Polar(HallRadius - 3.5f, angle + RampFootAngle);
            var to = Polar(HallRadius - 3.5f, angle + RampTopAngle, BalconyY);
            Ramp(root, "WallRamp", from, to, 5f, mat.Ziggurat);
        }

        // Balcony angles (degrees around the hall): the platform is centered a little before the balcony angle and the
        // wall ramp climbs to it from the counter-clockwise side, keeping the ramp length (~29 m at the default slope).
        private const float BalconyShift = 3f;
        private static float BalconyHalfAngle => BalconyHalfWidth / (HallRadius - 3.5f) * Mathf.Rad2Deg; // at the wall ramp
        private static float RampTopAngle => -BalconyShift + BalconyHalfAngle + 0.2f;
        private static float RampFootAngle => RampTopAngle + BalconyY * 1.83f / (HallRadius - 3.5f) * Mathf.Rad2Deg;

        private static bool InBalconyRamp(float a)
        {
            foreach (float b in Balconies)
            {
                float d = Mathf.DeltaAngle(b, a);
                if (d > -BalconyShift - BalconyHalfAngle - 4f && d < RampFootAngle + 4f)
                    return true;
            }
            return false;
        }

        private static void Bridge(Transform parent, string name, Vector3 from, Vector3 to, float width)
        {
            Vector3 dir = to - from;
            var go = Box(parent, name, (from + to) * 0.5f - Vector3.up * 0.4f, new Vector3(width, 0.8f, dir.magnitude), mat.Ziggurat);
            go.transform.rotation = Quaternion.LookRotation(new Vector3(dir.x, 0f, dir.z));
        }

        private static Vector3 Corner(int i, float offset)
            => new((i & 1) == 0 ? offset : -offset, 0f, (i & 2) == 0 ? offset : -offset);

        // ================================================================ Hall dressing

        private static void HallDressing(Transform level, Random rng)
        {
            var root = Group(level, "HallProps");
            NotWalkable(root.gameObject);
            // Obelisks flanking each opening, rows of tombs along the avenues, broken columns and bones.
            foreach (float a in HallOpenings)
            {
                foreach (float s in new[] { -1f, 1f })
                    Box(root, "Obelisk", Polar(HallRadius - 5f, a + s * 9f, 4.5f), new Vector3(1.8f, 9f, 1.8f), mat.Dark, YawFacing(a) + 45f);
                for (int i = 0; i < 2; i++)
                    foreach (float s in new[] { -1f, 1f })
                    {
                        float r = HallRadius - 12f - i * 5f;
                        var p = Polar(r, a) + Polar(7f * s, a + 90f);
                        if (Mathf.Abs(p.x) < Tier1Half + 8f && Mathf.Abs(p.z) < Tier1Half + 8f)
                            continue; // keep the ramps clear
                        Sarcophagus(root, p, YawFacing(a), rng);
                    }
            }
            for (int i = 0; i < S.hallDebris; i++)
            {
                float a = Range(rng, 0f, 360f);
                float r = Range(rng, Tier1Half + 14f, HallRadius - 3f);
                if (NearAny(a, HallOpenings, 12f) || InBalconyRamp(a))
                    continue;
                var p = Polar(r, a);
                if (Mathf.Abs(p.x) < Tier1Half + 8f && Mathf.Abs(p.z) < Tier1Half + 8f)
                    continue;
                if (rng.NextDouble() < S.brokenColumnShare)
                    Prop(root, Kit.BrokenColumn, p, Range(rng, 0f, 360f), Range(rng, 1.5f, 5f));
                else if (rng.NextDouble() < 0.5)
                    BonePile(root, p, rng);
                else
                    Prop(root, Kit.Rock, p, Range(rng, 0f, 360f), Range(rng, 0.8f, 2f));
            }
        }

        private static void Sarcophagus(Transform parent, Vector3 p, float yaw, Random rng)
        {
            if (!S.sarcophagiAndBones)
                return;
            var go = Box(parent, "Sarcophagus", p + Vector3.up * 0.55f, new Vector3(1.3f, 1.1f, 2.6f), mat.Trim, yaw);
            Box(go.transform.parent, "Lid", p + Vector3.up * 1.2f, new Vector3(1.5f, 0.25f, 2.8f), mat.Dark, yaw + Range(rng, -6f, 6f));
        }

        private static void BonePile(Transform parent, Vector3 p, Random rng)
        {
            if (!S.sarcophagiAndBones)
                return;
            for (int i = 0; i < 5; i++)
            {
                var bone = Box(parent, "Bone", p + new Vector3(Range(rng, -0.6f, 0.6f), 0.1f + i * 0.08f, Range(rng, -0.6f, 0.6f)),
                    new Vector3(0.12f, 0.12f, Range(rng, 0.5f, 0.9f)), mat.Bone, Range(rng, 0f, 360f));
                bone.GetComponent<Collider>().enabled = false;
            }
            var skull = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            skull.name = "Skull";
            Object.DestroyImmediate(skull.GetComponent<Collider>());
            skull.transform.SetParent(parent, false);
            skull.transform.position = p + Vector3.up * 0.35f;
            skull.transform.localScale = new Vector3(0.36f, 0.32f, 0.4f);
            skull.GetComponent<Renderer>().sharedMaterial = mat.Bone;
        }

        // ================================================================ Lights

        private static void Lights(Transform level)
        {
            var root = Group(level, "Braziers");
            NotWalkable(root.gameObject);
            for (float a = 0f; a < 360f; a += 15f)
            {
                bool inner = Mathf.RoundToInt(a / 15f) % 2 == 0;
                if (NearAny(a, HallOpenings, HallOpeningHalfAngle + 1f) && inner)
                    continue;
                Brazier(root, Polar(inner ? CorridorInner + 1.6f : CorridorOuter - 1.6f, a + 7.5f), 18f);
            }
            foreach (float angle in TeleporterRooms)
                RoomBraziers(root, angle);
            RoomBraziers(root, SpawnRoomAngle);
            // Hall: at the foot of each ziggurat ramp and on the balconies.
            float foot = Tier1Half + 6f, deck = Tier1Half - 6f;
            foreach (var p in new[] { new Vector3(foot, 0f, -foot - 1f), new Vector3(-foot, 0f, foot + 1f), new Vector3(-6f, Tier1Top, -deck), new Vector3(6f, Tier1Top, deck) })
                Brazier(root, p, 14f);
            foreach (float a in Balconies)
                Brazier(root, Polar(HallRadius - 1.2f, a - 7f, BalconyY), 12f);
        }

        private static void RoomBraziers(Transform root, float angle)
        {
            foreach (float u in new[] { RoomStart + 4f, RoomStart + RoomDepth - 4f })
                foreach (float s in new[] { -1f, 1f })
                    Brazier(root, Polar(u, angle) + Polar(s * (RoomHalfWidth - 2f), angle + 90f), 16f);
        }

        private static void Brazier(Transform parent, Vector3 p, float range)
        {
            var root = new GameObject("Brazier");
            root.transform.SetParent(parent, false);
            root.transform.position = p;
            var stand = Box(root.transform, "Stand", p + Vector3.up * 0.6f, new Vector3(0.35f, 1.2f, 0.35f), mat.Metal);
            stand.GetComponent<Collider>().enabled = false;
            Box(root.transform, "Bowl", p + Vector3.up * 1.3f, new Vector3(1f, 0.3f, 1f), mat.Metal, 45f);
            var flame = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            flame.name = "Flame";
            Object.DestroyImmediate(flame.GetComponent<Collider>());
            flame.transform.SetParent(root.transform, false);
            flame.transform.position = p + Vector3.up * 1.7f;
            flame.transform.localScale = new Vector3(0.6f, 0.8f, 0.6f);
            var renderer = flame.GetComponent<Renderer>();
            renderer.sharedMaterial = mat.Flame;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            var light = new GameObject("Light").AddComponent<Light>();
            light.transform.SetParent(root.transform, false);
            light.transform.position = p + Vector3.up * 2.2f;
            light.type = LightType.Point;
            light.color = new Color(1f, 0.62f, 0.3f);
            light.range = range * S.brazierRange;
            light.intensity = 6f;
            light.shadows = LightShadows.None;
        }

        // ================================================================ Gameplay spots

        private static void Spots(Transform level)
        {
            var root = Group(level, "SpawnSpots");
            void S(SpawnSpotType type, Vector3 p) => MapTools.AddSpot(root.gameObject, type, p);
            float center = RoomStart + RoomDepth * 0.5f;
            foreach (float angle in TeleporterRooms)
            {
                S(SpawnSpotType.Teleporter, Polar(center, angle));
                foreach (float s in new[] { -1f, 1f })
                    S(SpawnSpotType.Interactable, Polar(RoomStart + RoomDepth - 3f, angle) + Polar(s * RoomHalfWidth * 0.69f, angle + 90f));
            }
            foreach (float s in new[] { -1f, 1f })
                S(SpawnSpotType.Interactable, Polar(RoomStart + 8f, SpawnRoomAngle) + Polar(s * RoomHalfWidth * 0.62f, SpawnRoomAngle + 90f));
            // Corridor alcoves (between the sarcophagi), hall, ziggurat deck, balconies.
            float mid = (CorridorInner + CorridorOuter) * 0.5f;
            for (float a = 24f; a < 360f; a += 48f)
                S(SpawnSpotType.Interactable, Polar(mid + 3f, a));
            foreach (float a in new[] { 20f, 70f, 110f, 160f, 200f, 250f, 290f, 340f })
                S(SpawnSpotType.Interactable, Polar(HallRadius - 10f, a));
            S(SpawnSpotType.Interactable, new Vector3(-12f * Tier1Half / 26f, Tier1Top, -(Tier1Half - 6f)));
            S(SpawnSpotType.Interactable, new Vector3(12f * Tier1Half / 26f, Tier1Top, Tier1Half - 6f));
            S(SpawnSpotType.Interactable, new Vector3(Mathf.Max(Tier1Half - 6f, PillarOffset - PillarHalf + 0.5f), Tier1Top, -4f));
            foreach (float a in Balconies.Skip(2))
                S(SpawnSpotType.Interactable, Polar(BalconyRadius, a, BalconyY));
            S(SpawnSpotType.Merchant, Polar(HallRadius - 12f, 255f));
        }

        /// <summary>Rune secret: bonuses only on this map (the Lich King belongs to the skull ritual).</summary>
        private static void Secret(Transform level)
        {
            var root = Group(level, "Secret");
            root.gameObject.AddComponent<MapSecret>().bossCard = null;
            var rooms = TeleporterRooms;
            void S(SpawnSpotType type, Vector3 p, string name)
            {
                MapTools.AddSpot(root.gameObject, type, p);
                root.GetChild(root.childCount - 1).name = name;
            }
            S(SpawnSpotType.SecretAltar, Balconies.Length > 0 ? Polar(BalconyRadius, Balconies[0], BalconyY) : Polar(HallRadius - 8f, 45f), "AltarSpot_BalconyNE");
            S(SpawnSpotType.SecretAltar, Polar(RoomStart + RoomDepth - 5f, rooms[3 % rooms.Length]), "AltarSpot_Room150");
            S(SpawnSpotType.SecretAltar, Polar(HallRadius - 8f, 300f), "AltarSpot_HallSE");
            var fragments = new (Vector3 p, string name)[]
            {
                (new Vector3(10f, SummitY + 1f, PillarOffset), "RingBridgeNorth"),
                (new Vector3(PillarOffset, SummitY + 1f, PillarOffset), "PillarNE"),
                (new Vector3(-PillarOffset, SummitY + 1f, -PillarOffset), "PillarSW"),
                (Balconies.Length > 1 ? Polar(BalconyRadius + 3f, Balconies[1], BalconyY + 1f) : Polar(HallRadius - 3f, 225f, 0.8f), "BalconySW"),
                (new Vector3(-13.5f, 0.5f, -Tier1Half - 1.2f), "ZigguratFootSouth"),
                (Polar(CorridorOuter - 2f, 132f, 1.8f), "CorridorTomb"),
                (Polar(RoomStart + RoomDepth - 1f, rooms[1 % rooms.Length], 1.7f), "Room30Dais"),
                (Polar(RoomStart + RoomDepth - 2f, SpawnRoomAngle, 1f) + Polar(6f, SpawnRoomAngle + 90f), "VestibuleGate"),
                (Polar(HallRadius - 3f, 160f, 0.8f), "HallWest"),
                (new Vector3(-Tier1Half + 2f, Tier1Top + 0.8f, 8f), "DeckWest")
            };
            foreach (var (p, name) in fragments)
                S(SpawnSpotType.SecretFragment, p, $"FragmentSpot_{name}");
        }

        /// <summary>Cursed skulls: 4 of these 10 mounts get a skull each stage; destroying them summons the Lich King on the summit.</summary>
        private static void Ritual(Transform level)
        {
            var root = Group(level, "SkullRitual");
            root.position = new Vector3(0f, SummitY, 5f);
            var ritual = root.gameObject.AddComponent<SkullRitual>();
            ritual.bossCard = AssetDatabase.LoadAssetAtPath<SpawnCard>("Assets/_Project/Configs/Enemies/SpawnCard_Secret_LichKing.asset");
            ritual.skullCount = 4;
            ritual.bossTitle = "Le Roi-liche";

            var mounts = Group(level, "SkullMounts");
            NotWalkable(mounts.gameObject);
            void Mount(Vector3 p, float yaw, string name)
            {
                Box(mounts, "Shelf", p - Vector3.up * 0.15f, new Vector3(1.6f, 0.3f, 1.2f), mat.Trim, yaw);
                MapTools.AddSpot(root.gameObject, SpawnSpotType.RitualSkull, p);
                var spot = root.GetChild(root.childCount - 1);
                spot.name = $"SkullSpot_{name}";
                spot.position = p;
                spot.rotation = Quaternion.Euler(0f, yaw, 0f);
            }
            // Corridor outer wall (facing the hall), room back walls, ziggurat pillars, balcony, hall lintel.
            var doors = TeleporterRooms.Append(SpawnRoomAngle).ToArray();
            foreach (float wanted in new[] { 50f, 130f, 230f, 310f })
            {
                float a = wanted;
                while (NearAny(a, doors, DoorHalfAngle + 2f))
                    a += 4f; // not in a doorway
                Mount(Polar(CorridorOuter - 0.6f, a, 3f), YawFacing(a) + 180f, $"Corridor{Mathf.RoundToInt(wanted)}");
            }
            var rooms = TeleporterRooms;
            foreach (float a in new[] { 1, 3, 0 }.Select(i => rooms[i % rooms.Length]).Distinct())
                Mount(Polar(RoomStart + RoomDepth - 0.6f, a, 5f), YawFacing(a) + 180f, $"Room{Mathf.RoundToInt(a)}");
            Mount(new Vector3(PillarOffset + PillarHalf + 0.6f, Mathf.Lerp(Tier1Top, SummitY, 0.45f), -PillarOffset), 90f, "PillarSE");
            Mount(Polar(HallRadius - 0.6f, 228f, BalconyY + 3f), YawFacing(228f) + 180f, "BalconySW");
            Mount(Polar(HallRadius - 0.6f, 180f, CeilingY + 3f), YawFacing(180f) + 180f, "LintelWest");
        }

        // ================================================================ Atmosphere

        private static void Atmosphere()
        {
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogColor = S.fogColor;
            RenderSettings.fogDensity = S.fogDensity;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = S.ambientSky;
            RenderSettings.ambientEquatorColor = S.ambientEquator;
            RenderSettings.ambientGroundColor = S.ambientGround;
            RenderSettings.skybox = SkyMaterial();
            foreach (var light in Object.FindObjectsByType<Light>(FindObjectsInactive.Exclude))
            {
                if (light.type != LightType.Directional)
                    continue;
                light.color = S.moonColor;
                light.intensity = S.moonIntensity;
                light.shadows = LightShadows.Soft;
                light.transform.rotation = Quaternion.Euler(S.moonPitch, S.moonYaw, 0f);
            }
        }

        private static Material SkyMaterial()
        {
            string path = AssetFolder + "/M_Sky_Necropolis.mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material != null)
                return material;
            material = new Material(Shader.Find("Skybox/Procedural"));
            material.SetFloat("_SunSize", 0.03f);
            material.SetFloat("_AtmosphereThickness", 0.35f);
            material.SetColor("_SkyTint", new Color(0.3f, 0.25f, 0.45f));
            material.SetColor("_GroundColor", new Color(0.05f, 0.04f, 0.07f));
            material.SetFloat("_Exposure", 0.35f);
            AssetDatabase.CreateAsset(material, path);
            return material;
        }

        // ================================================================ Kit (pack props)

        /// <summary>Prefabs by category, from the settings (Assets block); see NecropolisMapSettings.NecropolisAssets.</summary>
        private static class Kit
        {
            private static Random variant;
            private static NecropolisMapSettings.NecropolisAssets A => S.assets;

            /// <summary>New variant sequence for this generation (separate from the layout: picking among prefabs moves nothing).</summary>
            public static void Reset() => variant = new Random(S.seed + 1);

            public static GameObject Column => One(A.columns);
            public static GameObject Statue => One(A.statues);
            public static GameObject BrokenColumn => One(A.brokenColumns);
            public static GameObject Rock => One(A.rocks);
            public static GameObject Campfire => One(A.campfires);
            public static GameObject MagicCircle => One(A.magicCircles);

            private static GameObject One(GameObject[] options)
            {
                variant ??= new Random(S.seed + 1);
                return MapSettingsAssets.One(variant, options?.Where(p => p != null).ToArray());
            }
        }

        private static GameObject Instantiate(Transform parent, GameObject prefab)
        {
            if (prefab == null)
                return null;
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
            return go;
        }

        /// <summary>Pack prop standing on p, scaled to the given height.</summary>
        private static void Prop(Transform parent, GameObject prefab, Vector3 p, float yaw, float height)
        {
            var go = Instantiate(parent, prefab);
            if (go == null)
                return;
            go.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
            var bounds = LocalBounds(prefab);
            float scale = height / Mathf.Max(0.01f, bounds.size.y);
            go.transform.localScale = prefab.transform.localScale * scale;
            go.transform.position = p - Vector3.up * (bounds.min.y * scale);
            MapTools.UseMeshCollider(go);
        }

        private static readonly Dictionary<GameObject, Bounds> propBounds = new();

        private static Bounds LocalBounds(GameObject prefab)
        {
            if (propBounds.TryGetValue(prefab, out var cached))
                return cached;
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            go.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            go.transform.localScale = Vector3.one;
            var renderers = go.GetComponentsInChildren<Renderer>();
            var bounds = renderers.Length > 0 ? renderers[0].bounds : new Bounds(Vector3.zero, Vector3.one);
            foreach (var r in renderers)
                bounds.Encapsulate(r.bounds);
            Object.DestroyImmediate(go);
            propBounds[prefab] = bounds;
            return bounds;
        }

        // ================================================================ Geometry helpers

        private static Vector3 Polar(float radius, float angle, float y = 0f)
        {
            float rad = angle * Mathf.Deg2Rad;
            return new Vector3(Mathf.Cos(rad) * radius, y, Mathf.Sin(rad) * radius);
        }

        /// <summary>Yaw whose local +z points away from the center at this angle (a wall segment's local x is then tangent).</summary>
        private static float YawFacing(float angle) => 90f - angle;

        private static bool NearAny(float angle, IEnumerable<float> angles, float halfAngle)
        {
            foreach (float a in angles)
                if (Mathf.Abs(Mathf.DeltaAngle(a, angle)) < halfAngle)
                    return true;
            return false;
        }

        /// <summary>Box in a room's frame: u radial (from the center), v lateral (counter-clockwise), y vertical.</summary>
        private static GameObject RoomBox(Transform parent, string name, float angle, float u0, float u1, float v0, float v1, float y0, float y1, Material material)
        {
            var center = Polar((u0 + u1) * 0.5f, angle) + Polar((v0 + v1) * 0.5f, angle + 90f) + Vector3.up * ((y0 + y1) * 0.5f);
            return Box(parent, name, center, new Vector3(v1 - v0, y1 - y0, u1 - u0), material, YawFacing(angle));
        }

        private static GameObject Box(Transform parent, string name, Vector3 center, Vector3 size, Material material, float yaw = 0f)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.SetPositionAndRotation(center, Quaternion.Euler(0f, yaw, 0f));
            go.AddComponent<MeshFilter>().sharedMesh = BoxMesh(size);
            go.AddComponent<MeshRenderer>().sharedMaterial = material;
            go.AddComponent<BoxCollider>().size = size;
            return go;
        }

        /// <summary>Walkable slab from the top of `from` to the top of `to` (keep it under ~30°).</summary>
        private static GameObject Ramp(Transform parent, string name, Vector3 from, Vector3 to, float width, Material material)
        {
            const float thickness = 0.8f;
            Vector3 dir = to - from;
            var go = Box(parent, name, Vector3.zero, new Vector3(width, thickness, dir.magnitude + 0.6f), material);
            go.transform.rotation = Quaternion.LookRotation(dir);
            go.transform.position = (from + to) * 0.5f - go.transform.up * (thickness * 0.5f);
            return go;
        }

        private static Transform Group(Transform parent, string name)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            return go.transform;
        }

        private static void Variants(Transform parent, string name, bool allowNone, params Action<Transform>[] options)
        {
            var group = Group(parent, name);
            var variant = group.gameObject.AddComponent<LayoutVariantGroup>();
            var so = new SerializedObject(variant);
            so.FindProperty("allowNone").boolValue = allowNone;
            so.ApplyModifiedPropertiesWithoutUndo();
            for (int i = 0; i < options.Length; i++)
                options[i](Group(group, $"Option{(char)('A' + i)}"));
        }

        /// <summary>Still an obstacle for the NavMesh, but nobody spawns or walks on its tops (walls, vaults, props).</summary>
        private static void NotWalkable(GameObject go)
        {
            var modifier = go.AddComponent<NavMeshModifier>();
            modifier.overrideArea = true;
            modifier.area = 1; // Not Walkable
            modifier.applyToChildren = true;
        }

        private static float Range(Random rng, float min, float max) => min + (float)rng.NextDouble() * (max - min);

        // ================================================================ Meshes (world-scaled UVs, stored in one asset)

        private const float Tile = 4f; // metres per texture repeat

        private static void PrepareMeshAsset()
        {
            if (!AssetDatabase.IsValidFolder(AssetFolder))
                AssetDatabase.CreateFolder("Assets/_Project/Scenes/Maps", "Necropolis");
            AssetDatabase.DeleteAsset(MeshAssetPath);
            meshContainer = new Mesh { name = "Map_Necropolis_Meshes" };
            AssetDatabase.CreateAsset(meshContainer, MeshAssetPath);
            boxMeshes.Clear();
        }

        private static Mesh Store(Mesh mesh)
        {
            mesh.RecalculateBounds();
            AssetDatabase.AddObjectToAsset(mesh, meshContainer);
            return mesh;
        }

        private static Mesh BoxMesh(Vector3 size)
        {
            var key = new Vector3(Mathf.Round(size.x * 100f) / 100f, Mathf.Round(size.y * 100f) / 100f, Mathf.Round(size.z * 100f) / 100f);
            if (boxMeshes.TryGetValue(key, out var cached))
                return cached;
            var h = key * 0.5f;
            var vertices = new List<Vector3>();
            var normals = new List<Vector3>();
            var uvs = new List<Vector2>();
            var triangles = new List<int>();
            void Face(Vector3 normal, Vector3 right, Vector3 up, float width, float height)
            {
                int start = vertices.Count;
                Vector3 c = Vector3.Scale(normal, h);
                Vector3 rx = right * (width * 0.5f), uy = up * (height * 0.5f);
                vertices.AddRange(new[] { c - rx - uy, c + rx - uy, c + rx + uy, c - rx + uy });
                for (int i = 0; i < 4; i++)
                    normals.Add(normal);
                uvs.AddRange(new[] { new Vector2(0f, 0f), new Vector2(width / Tile, 0f), new Vector2(width / Tile, height / Tile), new Vector2(0f, height / Tile) });
                triangles.AddRange(new[] { start, start + 2, start + 1, start, start + 3, start + 2 });
            }
            Face(Vector3.forward, Vector3.left, Vector3.up, key.x, key.y);
            Face(Vector3.back, Vector3.right, Vector3.up, key.x, key.y);
            Face(Vector3.right, Vector3.forward, Vector3.up, key.z, key.y);
            Face(Vector3.left, Vector3.back, Vector3.up, key.z, key.y);
            Face(Vector3.up, Vector3.right, Vector3.forward, key.x, key.z);
            Face(Vector3.down, Vector3.right, Vector3.back, key.x, key.z);
            var mesh = new Mesh { name = $"Box_{key.x}x{key.y}x{key.z}" };
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateTangents();
            boxMeshes[key] = Store(mesh);
            return mesh;
        }

        private static Mesh DiskMesh(float radius, int segments, float tile)
        {
            var vertices = new List<Vector3> { Vector3.zero };
            var uvs = new List<Vector2> { Vector2.zero };
            var triangles = new List<int>();
            for (int i = 0; i < segments; i++)
            {
                var p = Polar(radius, i * 360f / segments);
                vertices.Add(p);
                uvs.Add(new Vector2(p.x, p.z) / tile);
                int a = i + 1, b = (i + 1) % segments + 1;
                triangles.AddRange(new[] { 0, b, a });
            }
            var mesh = new Mesh { name = "Disk" };
            mesh.SetVertices(vertices);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateTangents();
            return Store(mesh);
        }

        /// <summary>Flat ring with a bottom face at y0 (seen from below) and a top face at y1.</summary>
        private static Mesh AnnulusMesh(float inner, float outer, float y0, float y1, int segments, float tile)
        {
            var vertices = new List<Vector3>();
            var uvs = new List<Vector2>();
            var triangles = new List<int>();
            foreach (var (y, up) in new[] { (y0, false), (y1, true) })
            {
                int start = vertices.Count;
                for (int i = 0; i <= segments; i++)
                {
                    float a = i * 360f / segments;
                    var pi = Polar(inner, a, y);
                    var po = Polar(outer, a, y);
                    vertices.Add(pi);
                    vertices.Add(po);
                    uvs.Add(new Vector2(pi.x, pi.z) / tile);
                    uvs.Add(new Vector2(po.x, po.z) / tile);
                }
                for (int i = 0; i < segments; i++)
                {
                    int a = start + i * 2, b = a + 2;
                    if (up)
                        triangles.AddRange(new[] { a, a + 1, b, b, a + 1, b + 1 });
                    else
                        triangles.AddRange(new[] { a, b, a + 1, b, b + 1, a + 1 });
                }
            }
            var mesh = new Mesh { name = "Annulus" };
            mesh.SetVertices(vertices);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateTangents();
            return Store(mesh);
        }

        // ================================================================ Materials (procedural stone textures)

        private static Materials CreateMaterials() => new()
        {
            Wall = StoneMaterial("Wall", new Color(0.36f, 0.34f, 0.38f), bricks: true, 0.5f),
            Floor = StoneMaterial("Floor", new Color(0.28f, 0.26f, 0.29f), bricks: false, 1f),
            Dark = StoneMaterial("Dark", new Color(0.17f, 0.16f, 0.19f), bricks: false, 0.25f),
            Trim = StoneMaterial("Trim", new Color(0.46f, 0.43f, 0.45f), bricks: false, 0.12f),
            Ziggurat = StoneMaterial("Ziggurat", new Color(0.42f, 0.38f, 0.33f), bricks: true, 1f),
            Bone = PrototypeSceneBuilder.Mat("M_Map_NecroBone", new Color(0.78f, 0.74f, 0.64f)),
            Metal = PrototypeSceneBuilder.Mat("M_Map_NecroIron", new Color(0.12f, 0.11f, 0.11f)),
            Flame = PrototypeSceneBuilder.Mat("M_Map_NecroFlame", new Color(1f, 0.55f, 0.18f), unlit: true),
            Rune = PrototypeSceneBuilder.Mat("M_Map_NecroRune", new Color(0.6f, 0.3f, 1f), unlit: true)
        };

        /// <summary>Lit material with a generated stone texture: bricks (staggered courses) or flagstones (large slabs).</summary>
        private static Material StoneMaterial(string name, Color color, bool bricks, float courses)
        {
            string texturePath = $"{AssetFolder}/T_Necro_{name}.asset";
            string materialPath = $"{AssetFolder}/M_Necro_{name}.mat";
            const int size = 256;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, true) { name = $"T_Necro_{name}", wrapMode = TextureWrapMode.Repeat };
            int rows = bricks ? Mathf.Max(2, Mathf.RoundToInt(8f * courses)) : 2;
            int cols = bricks ? Mathf.Max(1, rows / 2) : 2;
            var seed = new Random(name.GetHashCode());
            float[] tint = new float[rows * cols * 2];
            for (int i = 0; i < tint.Length; i++)
                tint[i] = Range(seed, -0.08f, 0.08f);
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float u = x / (float)size, v = y / (float)size;
                    int row = Mathf.FloorToInt(v * rows);
                    float shifted = u * cols + (row % 2 == 1 ? 0.5f : 0f);
                    int col = Mathf.FloorToInt(shifted) % cols;
                    float fx = shifted - Mathf.Floor(shifted), fy = v * rows - row;
                    float edge = Mathf.Min(Mathf.Min(fx, 1f - fx) * size / cols, Mathf.Min(fy, 1f - fy) * size / rows);
                    float mortar = Mathf.SmoothStep(0f, 2.5f, edge);
                    float n = Mathf.PerlinNoise(u * 14f + name.Length, v * 14f) * 0.5f + Mathf.PerlinNoise(u * 48f, v * 48f + 7f) * 0.25f;
                    float k = 0.8f + n * 0.4f + tint[(row * cols + col) % tint.Length];
                    var c = color * Mathf.Lerp(0.45f, k, mortar);
                    c.a = 0.08f + n * 0.1f; // low smoothness, slightly varied
                    texture.SetPixel(x, y, c);
                }
            texture.Apply(true);
            AssetDatabase.DeleteAsset(texturePath);
            AssetDatabase.CreateAsset(texture, texturePath);

            var material = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
            if (material == null)
            {
                material = new Material(Shader.Find("Universal Render Pipeline/Lit"));
                AssetDatabase.CreateAsset(material, materialPath);
            }
            material.SetTexture("_BaseMap", texture);
            material.SetColor("_BaseColor", Color.white);
            material.SetFloat("_Smoothness", 0.35f);
            material.SetFloat("_SmoothnessTextureChannel", 0f); // albedo alpha
            EditorUtility.SetDirty(material);
            return material;
        }
    }
}
