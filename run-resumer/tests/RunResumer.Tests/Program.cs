using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Runtime.Loader;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Relics;
using MegaCrit.Sts2.Core.Entities.Rngs;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Platform;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Runs.History;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.MapDrawing;
using MegaCrit.Sts2.Core.Saves.Runs;
using MegaCrit.Sts2.Core.Unlocks;
using RunResumer;
using RunResumer.Proto;
using RunResumer.Storage;

namespace RunResumer.Tests;

internal static class Program
{
    public static int Main()
    {
        RunArchiveStorage.SuppressGameLogging = true;
        TestExtraDllsLoadOrderAndRule3Compliance();
        TestHarmonyPatchTargetsResolve();
        TestRoundTripAndCompression();
        TestShareExportImportAndValidation();
        TestStorageStatsAndPruneOldest();
        TestModStorageMigrationZeroDataLoss();
        Console.WriteLine("ALL TESTS PASSED");
        return 0;
    }

    private sealed class IsolatedModLoadContext : AssemblyLoadContext
    {
        public IsolatedModLoadContext() : base(isCollectible: true) { }
        protected override Assembly? Load(AssemblyName assemblyName) => null;
    }

    private sealed class FakeModStorageBackend : IModStorageBackend
    {
        private readonly Dictionary<string, byte[]> _blobs = new(StringComparer.Ordinal);

        public int WriteBytesCalls { get; private set; }
        public int WriteTextCalls { get; private set; }
        public Func<string, byte[], bool>? ShouldFailWriteBytes { get; set; }
        public Func<string, string, bool>? ShouldFailWriteText { get; set; }
        public Func<string, byte[], byte[]>? CorruptReadBytes { get; set; }

        public bool Exists(string name) => _blobs.ContainsKey(name);

        public byte[]? ReadBytes(string name)
        {
            if (!_blobs.TryGetValue(name, out byte[]? data))
            {
                return null;
            }

            byte[] copy = (byte[])data.Clone();
            return CorruptReadBytes != null ? CorruptReadBytes(name, copy) : copy;
        }

        public bool WriteBytes(string name, byte[] data)
        {
            WriteBytesCalls++;
            if (ShouldFailWriteBytes?.Invoke(name, data) == true)
            {
                return false;
            }

            _blobs[name] = (byte[])data.Clone();
            return true;
        }

        public string? ReadText(string name) =>
            _blobs.TryGetValue(name, out byte[]? data) ? Encoding.UTF8.GetString(data) : null;

        public bool WriteText(string name, string text)
        {
            WriteTextCalls++;
            if (ShouldFailWriteText?.Invoke(name, text) == true)
            {
                return false;
            }

            _blobs[name] = Encoding.UTF8.GetBytes(text);
            return true;
        }

        public bool Delete(string name) => _blobs.Remove(name);

        public IReadOnlyList<string> List(string folder)
        {
            string prefix = folder + "/";
            return _blobs.Keys
                .Where(k => k.StartsWith(prefix, StringComparison.Ordinal))
                .OrderBy(k => k, StringComparer.Ordinal)
                .ToList();
        }

        public byte[]? PeekRawBytes(string name) =>
            _blobs.TryGetValue(name, out byte[]? data) ? (byte[])data.Clone() : null;

        public void SeedRawBytes(string name, byte[] data) =>
            _blobs[name] = (byte[])data.Clone();
    }

    private static string ResolveModProjectRoot()
    {
        DirectoryInfo? dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "RunResumer.csproj")) &&
                File.Exists(Path.Combine(dir.FullName, "RunResumer.json")))
            {
                return dir.FullName;
            }
            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate RunResumer project root from AppContext.BaseDirectory.");
    }

    private static void TestExtraDllsLoadOrderAndRule3Compliance()
    {
        string modRoot = ResolveModProjectRoot();
        string config = AppContext.BaseDirectory.Contains($"{Path.DirectorySeparatorChar}Debug{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
            ? "Debug"
            : "Release";
        string outDir = Path.Combine(modRoot, "bin", config, "net9.0");
        string mainDll = Path.Combine(outDir, "RunResumer.dll");
        string protobufDll = Path.Combine(outDir, "Google.Protobuf.dll");
        string manifestPath = Path.Combine(modRoot, "RunResumer.json");

        Assert(File.Exists(mainDll), $"Expected {mainDll} to exist");
        Assert(File.Exists(protobufDll), $"Expected {protobufDll} to exist");
        Assert(!File.Exists(Path.Combine(outDir, "RunResumer.Core.dll")), "RunResumer.Core.dll must not exist in single-assembly build");
        Assert(File.Exists(manifestPath), $"Expected {manifestPath} to exist");

        JsonNode manifestNode = JsonNode.Parse(File.ReadAllText(manifestPath))!;
        Assert(manifestNode["min_game_version"]?.GetValue<string>() == "v0.115.0", "RunResumer.json min_game_version must be v0.115.0");
        string[] extraDlls = manifestNode["extra_dlls"]?.AsArray().Select(n => n!.GetValue<string>()).ToArray() ?? Array.Empty<string>();
        Assert(extraDlls.SequenceEqual(new[] { "Google.Protobuf.dll" }), "RunResumer.json extra_dlls must declare [\"Google.Protobuf.dll\"]");

        // Verify zero Rule 3 runtime loading / assembly resolution MemberRefs in RunResumer.dll
        using (FileStream fs = File.OpenRead(mainDll))
        using (PEReader peReader = new PEReader(fs))
        {
            MetadataReader md = peReader.GetMetadataReader();
            foreach (MemberReferenceHandle handle in md.MemberReferences)
            {
                MemberReference mr = md.GetMemberReference(handle);
                string memberName = md.GetString(mr.Name);
                string parentName = mr.Parent.Kind == HandleKind.TypeReference
                    ? md.GetString(md.GetTypeReference((TypeReferenceHandle)mr.Parent).Name)
                    : string.Empty;

                Assert(!(parentName == "Assembly" && memberName is "LoadFrom" or "LoadFile" or "Load"),
                    $"Forbidden Assembly.{memberName} reference found in RunResumer.dll");
                Assert(!(parentName == "AssemblyLoadContext" && memberName is "LoadFromAssemblyPath" or "LoadFromStream" or "add_Resolving"),
                    $"Forbidden AssemblyLoadContext.{memberName} reference found in RunResumer.dll");
                Assert(!(parentName == "ProjectSettings" && memberName == "LoadResourcePack"),
                    "Forbidden ProjectSettings.LoadResourcePack reference found in RunResumer.dll");
                Assert(!(parentName == "AppDomain" && memberName == "add_AssemblyResolve"),
                    "Forbidden AppDomain.add_AssemblyResolve reference found in RunResumer.dll");
            }
        }

        // Simulate STS2 ModManager: load extra_dlls first into the ALC, then RunResumer.dll, then GetTypes()
        IsolatedModLoadContext alc = new IsolatedModLoadContext();
        Assembly extraLoaded = alc.LoadFromAssemblyPath(protobufDll);
        Assert(extraLoaded.GetTypes().Length > 0, "Google.Protobuf.dll types failed to load");

        Assembly loaded = alc.LoadFromAssemblyPath(mainDll);
        Type[] types = loaded.GetTypes();
        Type? entryType = types.FirstOrDefault(t => t.GetCustomAttribute<ModInitializerAttribute>() != null);
        Assert(entryType != null, "ModInitializerAttribute not found on RunResumer.dll");
        Assert(entryType!.FullName == "RunResumer.RunResumerEntry", $"Unexpected entry type: {entryType.FullName}");
        Assert(entryType.GetMethod("Initialize", BindingFlags.Public | BindingFlags.Static) != null, "Initialize() missing on RunResumerEntry");
        Assert(entryType.GetMethod("Shutdown", BindingFlags.Public | BindingFlags.Static) != null, "Shutdown() missing on RunResumerEntry");
        Assert(types.Any(t => t.Name == "RunArchive"), "RunArchive type missing from RunResumer.dll");

        using (Stream? iconStream = loaded.GetManifestResourceStream("RunResumer.Assets.run_resumer_icon.png"))
        {
            Assert(iconStream != null, "Embedded icon resource RunResumer.Assets.run_resumer_icon.png missing from RunResumer.dll");
            byte[] header = new byte[4];
            int read = iconStream!.Read(header, 0, 4);
            Assert(read == 4 && header[0] == 0x89 && header[1] == 0x50 && header[2] == 0x4E && header[3] == 0x47,
                "Embedded icon resource is not a valid PNG");
        }
        alc.Unload();

        Console.WriteLine("[PASS] Verified RunResumer.dll single-assembly extra_dlls load order & Rule 3 compliance");
    }

    private static void TestHarmonyPatchTargetsResolve()
    {
        Assembly modAssembly = typeof(RunResumerEntry).Assembly;
        int checkedPatches = 0;

        foreach (Type type in modAssembly.GetTypes())
        {
            List<HarmonyMethod> infos = HarmonyMethodExtensions.GetFromType(type);
            if (infos == null || infos.Count == 0)
            {
                continue;
            }

            HarmonyMethod merged = HarmonyMethod.Merge(infos);
            Assert(merged.declaringType != null, $"Patch {type.FullName} missing declaringType");
            Assert(!string.IsNullOrEmpty(merged.methodName), $"Patch {type.FullName} missing methodName");

            MethodBase? target = merged.methodType switch
            {
                MethodType.Getter => AccessTools.PropertyGetter(merged.declaringType, merged.methodName),
                MethodType.Setter => AccessTools.PropertySetter(merged.declaringType, merged.methodName),
                MethodType.Constructor => AccessTools.Constructor(merged.declaringType, merged.argumentTypes),
                _ => AccessTools.Method(merged.declaringType, merged.methodName, merged.argumentTypes)
            };

            Assert(target != null, $"Could not resolve Harmony target {merged.declaringType?.FullName}.{merged.methodName} on {type.FullName}");

            // Verify patch method parameter names/types exist on the patch class.
            MethodInfo? prefix = AccessTools.Method(type, "Prefix");
            MethodInfo? postfix = AccessTools.Method(type, "Postfix");
            Assert(prefix != null || postfix != null, $"Patch {type.FullName} has neither Prefix nor Postfix");
            checkedPatches++;
        }

        Assert(checkedPatches == 21, $"Expected 21 patch classes, checked {checkedPatches}");
        Assert(AccessTools.Field(typeof(SaveManager), "_saveStore") != null, "SaveManager._saveStore missing");
        Assert(AccessTools.Field(typeof(MegaCrit.Sts2.Core.Nodes.Screens.RunHistoryScreen.NRunHistory), "_history") != null, "NRunHistory._history missing");
        Assert(AccessTools.Field(typeof(MegaCrit.Sts2.Core.Nodes.Screens.RunHistoryScreen.NRunHistory), "_runNames") != null, "NRunHistory._runNames missing");
        Assert(AccessTools.Field(typeof(MegaCrit.Sts2.Core.Nodes.Screens.RunHistoryScreen.NRunHistory), "_index") != null, "NRunHistory._index missing");
        Assert(AccessTools.Field(typeof(MegaCrit.Sts2.Core.Nodes.Screens.MainMenu.NSubmenu), "_stack") != null, "NSubmenu._stack missing");
        Assert(AccessTools.Field(typeof(MegaCrit.Sts2.Core.Nodes.Screens.NRunSubmenuStack), "_runHistoryScreenScene") != null, "NRunSubmenuStack._runHistoryScreenScene missing");
        Assert(AccessTools.Field(typeof(MegaCrit.Sts2.Core.Nodes.Screens.ModdingScreen.NModdingScreen), "_modInfoContainer") != null, "NModdingScreen._modInfoContainer missing");
        Assert(AccessTools.Field(typeof(MegaCrit.Sts2.Core.Nodes.Screens.ModdingScreen.NModdingScreen), "_modRowContainer") != null, "NModdingScreen._modRowContainer missing");
        Assert(AccessTools.Field(typeof(MegaCrit.Sts2.Core.Nodes.Screens.ModdingScreen.NModMenuRow), "_isSelected") != null, "NModMenuRow._isSelected missing");
        Assert(AccessTools.Field(typeof(MegaCrit.Sts2.Core.Nodes.Screens.NRunSubmenuStack), "_runHistoryScreen") != null, "NRunSubmenuStack._runHistoryScreen missing");
        Console.WriteLine($"[PASS] Verified all {checkedPatches} Harmony patch targets resolve against sts2.dll");
    }

    private static void TestRoundTripAndCompression()
    {
        const int totalFloors = 50;
        List<SerializableRun> originalFloors = new();
        List<List<MapPointHistoryEntry>> fullMapPointHistory = new()
        {
            new List<MapPointHistoryEntry>(),
            new List<MapPointHistoryEntry>(),
            new List<MapPointHistoryEntry>()
        };

        SerializableRun? current = null;
        long totalRawJsonBytes = 0;

        for (int floor = 1; floor <= totalFloors; floor++)
        {
            int actIdx = floor <= 16 ? 0 : (floor <= 33 ? 1 : 2);
            current = BuildFloorRun(floor, actIdx, fullMapPointHistory);
            originalFloors.Add(current);

            string json = JsonSerializationUtility.ToJson(current);
            totalRawJsonBytes += Encoding.UTF8.GetByteCount(json);

            // Simulate appending floor to history after room completion
            fullMapPointHistory[actIdx].Add(new MapPointHistoryEntry
            {
                MapPointType = floor % 5 == 0 ? MapPointType.Elite : MapPointType.Monster,
                Rooms = new List<MapPointRoomHistoryEntry>
                {
                    new MapPointRoomHistoryEntry
                    {
                        RoomType = RoomType.Monster,
                        ModelId = new ModelId("ENCOUNTER", "SLIMES_SMALL")
                    }
                },
                PlayerStats = new List<PlayerMapPointHistoryEntry>
                {
                    new PlayerMapPointHistoryEntry
                    {
                        PlayerId = 1uL,
                        CurrentHp = 70 - (floor % 12),
                        MaxHp = 80 + actIdx * 5,
                        CurrentGold = 99 + floor * 15
                    }
                }
            });
        }

        RunArchive archive = RunArchiveCodec.CreateNewArchive(originalFloors[0]);
        for (int i = 0; i < originalFloors.Count; i++)
        {
            RunArchiveCodec.UpsertFloor(archive, originalFloors[i], i + 1);
        }

        // Verify reload truncation: re-upserting floor 25 drops floors 26..50, then re-adding restores 50.
        RunArchiveCodec.UpsertFloor(archive, originalFloors[24], 25);
        Assert(archive.Floors.Count == 25, $"Expected 25 floors after truncation, got {archive.Floors.Count}");
        for (int i = 25; i < originalFloors.Count; i++)
        {
            RunArchiveCodec.UpsertFloor(archive, originalFloors[i], i + 1);
        }

        Stopwatch sw = Stopwatch.StartNew();
        byte[] compressed = RunArchiveCodec.SerializeCompressed(archive);
        RunArchive decodedArchive = RunArchiveCodec.DeserializeCompressed(compressed);
        sw.Stop();

        RunHistory fullHistory = new RunHistory
        {
            StartTime = originalFloors[0].StartTime,
            MapPointHistory = fullMapPointHistory
        };

        for (int floor = 1; floor <= totalFloors; floor++)
        {
            SerializableRun expected = originalFloors[floor - 1];
            SerializableRun actual = RunArchiveCodec.ReconstructRun(decodedArchive, floor, fullHistory);

            string expectedJson = JsonSerializationUtility.ToJson(expected);
            string actualJson = JsonSerializationUtility.ToJson(actual);
            if (!string.Equals(expectedJson, actualJson, StringComparison.Ordinal))
            {
                throw new Exception($"Round-trip JSON mismatch at floor {floor}!\nExpected:\n{expectedJson}\nActual:\n{actualJson}");
            }
        }

        double ratio = (double)compressed.Length / totalRawJsonBytes * 100.0;
        Console.WriteLine(
            $"[PASS] 50-floor round-trip exact JSON match! Raw JSON total={totalRawJsonBytes:N0} bytes, " +
            $"Compressed Protobuf={compressed.Length:N0} bytes ({ratio:F2}% of raw, {sw.ElapsedMilliseconds} ms round-trip)");
    }

    private static void TestShareExportImportAndValidation()
    {
        List<List<MapPointHistoryEntry>> fullMapPointHistory = new()
        {
            new List<MapPointHistoryEntry>(),
            new List<MapPointHistoryEntry>(),
            new List<MapPointHistoryEntry>()
        };

        List<SerializableRun> floors = new();
        for (int floor = 1; floor <= 5; floor++)
        {
            SerializableRun run = BuildFloorRun(floor, 0, fullMapPointHistory);
            floors.Add(run);
            fullMapPointHistory[0].Add(new MapPointHistoryEntry
            {
                MapPointType = MapPointType.Monster,
                Rooms = new List<MapPointRoomHistoryEntry>
                {
                    new MapPointRoomHistoryEntry
                    {
                        RoomType = RoomType.Monster,
                        ModelId = new ModelId("ENCOUNTER", "SLIMES_SMALL")
                    }
                },
                PlayerStats = new List<PlayerMapPointHistoryEntry>
                {
                    new PlayerMapPointHistoryEntry
                    {
                        PlayerId = 1uL,
                        CurrentHp = 70,
                        MaxHp = 80,
                        CurrentGold = 99 + floor * 10
                    }
                }
            });
        }

        RunArchive archive = RunArchiveCodec.CreateNewArchive(floors[0]);
        for (int i = 0; i < floors.Count; i++)
        {
            RunArchiveCodec.UpsertFloor(archive, floors[i], i + 1);
        }

        RunHistory history = new RunHistory
        {
            SchemaVersion = 11,
            StartTime = floors[0].StartTime,
            Seed = "TESTSEED123",
            Ascension = 10,
            BuildId = "v0.113.1",
            Players = new List<RunHistoryPlayer>
            {
                new RunHistoryPlayer
                {
                    Id = 1uL,
                    Character = new ModelId("CHARACTER", "IRONCLAD")
                }
            },
            MapPointHistory = fullMapPointHistory
        };

        byte[] shareBytes = RunShareService.CreateShareBytes(history, archive);

        ShareImportPayload parsed = RunShareService.ValidateAndParseShare(
            shareBytes,
            expectedRunSchemaVersion: floors[0].SchemaVersion,
            maxHistorySchemaVersion: 11,
            isModelKnown: _ => true);

        Assert(parsed.FloorCount == 5, $"Expected 5 floors in parsed share, got {parsed.FloorCount}");
        Assert(parsed.History.StartTime == history.StartTime, "Parsed history StartTime mismatch");
        Assert(parsed.Archive.StartTime == archive.StartTime, "Parsed archive StartTime mismatch");

        for (int floor = 1; floor <= 5; floor++)
        {
            string expectedJson = JsonSerializationUtility.ToJson(floors[floor - 1]);
            string actualJson = JsonSerializationUtility.ToJson(
                RunArchiveCodec.ReconstructRun(parsed.Archive, floor, parsed.History));
            Assert(string.Equals(expectedJson, actualJson, StringComparison.Ordinal), $"Share round-trip mismatch on floor {floor}");
        }

        // Verify StartTime collision resolution updates both RunHistory and RunArchive cleanly.
        long collidedStartTime = RunShareService.ResolveUniqueStartTime(
            parsed.History.StartTime,
            candidate => candidate == history.StartTime || candidate == history.StartTime + 1);
        Assert(collidedStartTime == history.StartTime + 2, $"Expected StartTime+2 on collision, got {collidedStartTime}");

        Assert(!archive.IsImported, "Locally created archive should not be marked imported");

        RunHistory renamedHistory = RunShareService.ApplyStartTime(parsed.RawRunJson, parsed.Archive, collidedStartTime);
        Assert(renamedHistory.StartTime == collidedStartTime, "Renamed RunHistory StartTime mismatch");
        Assert(parsed.Archive.StartTime == collidedStartTime, "Renamed RunArchive StartTime mismatch");
        SerializableRun renamedReconstructed = RunArchiveCodec.ReconstructRun(parsed.Archive, 3, renamedHistory);
        Assert(renamedReconstructed.StartTime == collidedStartTime, "Reconstructed run StartTime mismatch after collision rename");

        // Verify imported marker persistence through compression and export cleanup.
        parsed.Archive.IsImported = true;
        RunArchive roundTrippedImported = RunArchiveCodec.DeserializeCompressed(
            RunArchiveCodec.SerializeCompressed(parsed.Archive));
        Assert(roundTrippedImported.IsImported, "IsImported flag did not persist through archive serialization");

        byte[] reExportBytes = RunShareService.CreateShareBytes(renamedHistory, roundTrippedImported);
        ShareImportPayload reExportParsed = RunShareService.ValidateAndParseShare(
            reExportBytes,
            expectedRunSchemaVersion: floors[0].SchemaVersion,
            maxHistorySchemaVersion: 11,
            isModelKnown: _ => true);
        Assert(!reExportParsed.Archive.IsImported, "Exported zip should clear IsImported before packaging");

        RunShareService.EnsureCanDeleteImportedRun(isImported: true);
        ExpectShareRejection(
            () => RunShareService.EnsureCanDeleteImportedRun(isImported: false),
            "only imported runs");

        // Verify missing ModelId rejection.
        ExpectShareRejection(
            () => RunShareService.ValidateAndParseShare(
                shareBytes,
                expectedRunSchemaVersion: floors[0].SchemaVersion,
                maxHistorySchemaVersion: 11,
                isModelKnown: id => id.Entry != "REWARD_CARD_10"),
            "missing content");

        // Verify schema mismatch rejection.
        ExpectShareRejection(
            () => RunShareService.ValidateAndParseShare(
                shareBytes,
                expectedRunSchemaVersion: floors[0].SchemaVersion + 1,
                maxHistorySchemaVersion: 11,
                isModelKnown: _ => true),
            "schema");

        // Verify corrupt archive rejection.
        ExpectShareRejection(
            () => RunShareService.ValidateAndParseShare(
                new byte[] { 1, 2, 3, 4 },
                expectedRunSchemaVersion: floors[0].SchemaVersion,
                maxHistorySchemaVersion: 11,
                isModelKnown: _ => true),
            "corrupted");

        string defaultFileName = RunShareService.BuildDefaultFileName(history);
        Assert(defaultFileName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase), $"Expected .zip default filename, got {defaultFileName}");

        Console.WriteLine("[PASS] Verified .zip export/import round-trip, collision handling, and validation rejections");
    }

    private static void ExpectShareRejection(Action action, string expectedSubstring)
    {
        try
        {
            action();
        }
        catch (RunShareValidationException ex)
        {
            Assert(
                ex.Message.Contains(expectedSubstring, StringComparison.OrdinalIgnoreCase),
                $"Expected rejection message containing '{expectedSubstring}', got: {ex.Message}");
            return;
        }
        throw new Exception($"Expected RunShareValidationException containing '{expectedSubstring}', but no exception was thrown");
    }

    private static SerializableRun BuildFloorRun(
        int floor,
        int actIdx,
        List<List<MapPointHistoryEntry>> historySoFar)
    {
        List<SerializableActModel> acts = new();
        for (int a = 0; a < 3; a++)
        {
            acts.Add(new SerializableActModel
            {
                Id = new ModelId("ACT", $"ACT_{a + 1}"),
                SerializableRooms = new SerializableRoomSet
                {
                    EventIds = Enumerable.Range(0, 12).Select(i => new ModelId("EVENT", $"EVENT_{i}")).ToList(),
                    EventsVisited = a < actIdx ? 4 : (a == actIdx ? floor / 6 : 0),
                    NormalEncounterIds = Enumerable.Range(0, 14).Select(i => new ModelId("ENCOUNTER", $"MONSTER_{i}")).ToList(),
                    NormalEncountersVisited = a < actIdx ? 7 : (a == actIdx ? floor / 3 : 0),
                    EliteEncounterIds = Enumerable.Range(0, 5).Select(i => new ModelId("ENCOUNTER", $"ELITE_{i}")).ToList(),
                    EliteEncountersVisited = a < actIdx ? 2 : (a == actIdx ? floor / 10 : 0),
                    BossEncountersVisited = a < actIdx ? 1 : 0,
                    BossId = new ModelId("ENCOUNTER", $"BOSS_{a + 1}"),
                    SecondBossId = a == 2 ? new ModelId("ENCOUNTER", "BOSS_4") : null,
                    AncientId = new ModelId("EVENT", $"ANCIENT_{a + 1}")
                },
                SavedMap = a == actIdx ? BuildMap() : null
            });
        }

        List<SerializableCard> deck = new();
        int cardCount = 10 + floor / 3;
        for (int c = 0; c < cardCount; c++)
        {
            SerializableCard card = new SerializableCard
            {
                Id = new ModelId("CARD", c < 5 ? "STRIKE_IRONCLAD" : (c < 9 ? "DEFEND_IRONCLAD" : $"REWARD_CARD_{c}")),
                CurrentUpgradeLevel = c % 4 == 0 ? 1 : 0,
                FloorAddedToDeck = c >= 10 ? (c - 9) * 3 : null
            };
            if (c == 10)
            {
                card.Enchantment = new SerializableEnchantment
                {
                    Id = new ModelId("ENCHANTMENT", "SHARP"),
                    Amount = 2,
                    Props = new SavedProperties
                    {
                        ints = new List<SavedProperties.SavedProperty<int>> { new("Bonus", 3) }
                    }
                };
            }
            if (c == 2)
            {
                card.Props = new SavedProperties
                {
                    ints = new List<SavedProperties.SavedProperty<int>> { new("TimesPlayed", floor) },
                    bools = new List<SavedProperties.SavedProperty<bool>> { new("Activated", true) }
                };
            }
            deck.Add(card);
        }

        List<SerializableRelic> relics = new()
        {
            new SerializableRelic { Id = new ModelId("RELIC", "BURNING_BLOOD"), FloorAddedToDeck = 1 }
        };
        for (int r = 1; r <= floor / 5; r++)
        {
            relics.Add(new SerializableRelic
            {
                Id = new ModelId("RELIC", $"TEST_RELIC_{r}"),
                FloorAddedToDeck = r * 5,
                Props = r == 1
                    ? new SavedProperties { ints = new List<SavedProperties.SavedProperty<int>> { new("Counter", floor % 7) } }
                    : null
            });
        }

        List<SerializablePotion> potions = new()
        {
            new SerializablePotion { Id = new ModelId("POTION", "FIRE_POTION"), SlotIndex = 0 }
        };
        if (floor % 2 == 0)
        {
            potions.Add(new SerializablePotion { Id = new ModelId("POTION", "BLOCK_POTION"), SlotIndex = 1 });
        }

        List<List<MapPointHistoryEntry>> slicedHistory = new();
        foreach (List<MapPointHistoryEntry> actEntries in historySoFar)
        {
            if (actEntries.Count > 0)
            {
                slicedHistory.Add(actEntries.ToList());
            }
        }

        int actStartFloor = actIdx == 0 ? 1 : (actIdx == 1 ? 17 : 34);
        List<MapCoord> visitedCoords = new();
        for (int f = actStartFloor; f <= floor; f++)
        {
            visitedCoords.Add(new MapCoord((f - actStartFloor) % 7, f - actStartFloor));
        }

        return new SerializableRun
        {
            SchemaVersion = 21,
            Acts = acts,
            Modifiers = new List<SerializableModifier>
            {
                new SerializableModifier { Id = new ModelId("MODIFIER", "DRAFT") }
            },
            DailyTime = DateTimeOffset.FromUnixTimeSeconds(1760000000L),
            CurrentActIndex = actIdx,
            EventsSeen = Enumerable.Range(0, floor / 7).Select(i => new ModelId("EVENT", $"SEEN_{i}")).ToList(),
            PreFinishedRoom = null,
            SerializableOdds = new SerializableRunOddsSet
            {
                UnknownMapPointMonsterOddsValue = 0.1f + (floor % 4) * 0.1f,
                UnknownMapPointEliteOddsValue = 0.0f,
                UnknownMapPointTreasureOddsValue = 0.02f,
                UnknownMapPointShopOddsValue = 0.03f
            },
            SerializableSharedRelicGrabBag = BuildGrabBag(floor / 5),
            Players = new List<SerializablePlayer>
            {
                new SerializablePlayer
                {
                    NetId = 1uL,
                    CharacterId = new ModelId("CHARACTER", "IRONCLAD"),
                    CurrentHp = 72 - (floor % 15),
                    MaxHp = 80 + actIdx * 5,
                    MaxEnergy = 3,
                    MaxPotionSlotCount = 3,
                    Gold = 99 + floor * 15,
                    BaseOrbSlotCount = 0,
                    Deck = deck,
                    Relics = relics,
                    Potions = potions,
                    Rng = new SerializablePlayerRngSet
                    {
                        Seed = 123456789UL,
                        Rngs = new Dictionary<PlayerRngType, SerializableRng>
                        {
                            [PlayerRngType.Rewards] = new SerializableRng { counter = floor * 3, state0 = 11, state1 = 22, state2 = 33, state3 = 44 },
                            [PlayerRngType.Shops] = new SerializableRng { counter = floor, state0 = 55, state1 = 66, state2 = 77, state3 = 88 }
                        }
                    },
                    Odds = new SerializablePlayerOddsSet
                    {
                        CardRarityOddsValue = 0.03f + (floor % 5) * 0.01f,
                        PotionRewardOddsValue = 0.4f
                    },
                    RelicGrabBag = BuildGrabBag(floor / 10),
                    ExtraFields = new SerializableExtraPlayerFields
                    {
                        CardShopRemovalsUsed = floor / 15,
                        DamageDealt = floor * 42
                    },
                    UnlockState = new SerializableUnlockState
                    {
                        UnlockedEpochs = new List<string> { "NEOW_EPOCH", "IRONCLAD_EPOCH" },
                        EncountersSeen = new List<ModelId> { new("ENCOUNTER", "SLIMES_SMALL") },
                        NumberOfRuns = 12
                    },
                    DiscoveredCards = new List<ModelId> { new("CARD", "BASH") },
                    DiscoveredEnemies = new List<ModelId> { new("MONSTER", "JAW_WORM") },
                    DiscoveredEpochs = new List<string>(),
                    DiscoveredPotions = new List<ModelId> { new("POTION", "FIRE_POTION") },
                    DiscoveredRelics = new List<ModelId> { new("RELIC", "BURNING_BLOOD") }
                }
            },
            SerializableRng = new SerializableRunRngSet
            {
                Seed = "TESTSEED123",
                Rngs = new Dictionary<RunRngType, SerializableRng>
                {
                    [RunRngType.UpFront] = new SerializableRng { counter = 100, state0 = 1, state1 = 2, state2 = 3, state3 = 4 },
                    [RunRngType.MonsterAi] = new SerializableRng { counter = floor * 2, state0 = 5, state1 = 6, state2 = 7, state3 = 8 }
                }
            },
            VisitedMapCoords = visitedCoords,
            MapPointHistory = slicedHistory,
            SaveTime = 1760001000L + floor * 60,
            StartTime = 1760000500L,
            RunTime = floor * 45L,
            WinTime = 0L,
            Ascension = 10,
            NumReloads = 0,
            PlatformType = PlatformType.Steam,
            MapDrawings = new SerializableMapDrawings
            {
                drawings = new List<SerializablePlayerMapDrawings>
                {
                    new SerializablePlayerMapDrawings
                    {
                        playerId = 1uL,
                        lines = new List<SerializableMapDrawingLine>
                        {
                            new SerializableMapDrawingLine
                            {
                                isEraser = false,
                                mapPoints = new List<Vector2> { new(0.1f, 0.2f), new(0.3f, 0.4f) }
                            }
                        }
                    }
                }
            },
            ExtraFields = new SerializableExtraRunFields
            {
                StartedWithNeow = true,
                TestSubjectKills = 0,
                FreedRepy = false,
                UsedDebugCommand = false
            },
            GameMode = GameMode.Standard,
            IsCustomGame = false
        };
    }

    private static SerializableActMap BuildMap()
    {
        List<SerializableMapPoint> points = new();
        for (int r = 0; r < 15; r++)
        {
            for (int c = 0; c < 4; c++)
            {
                points.Add(new SerializableMapPoint
                {
                    Coord = new MapCoord(c, r),
                    PointType = (MapPointType)((r + c) % 6 + 1),
                    CanBeModified = true,
                    ChildCoords = r < 14
                        ? new List<MapCoord> { new(c, r + 1) }
                        : new List<MapCoord> { new(0, 15) }
                });
            }
        }

        return new SerializableActMap
        {
            Points = points,
            BossPoint = new SerializableMapPoint
            {
                Coord = new MapCoord(0, 15),
                PointType = MapPointType.Boss,
                CanBeModified = false
            },
            StartingPoint = new SerializableMapPoint
            {
                Coord = new MapCoord(0, -1),
                PointType = MapPointType.Ancient,
                CanBeModified = false,
                ChildCoords = new List<MapCoord> { new(0, 0), new(1, 0) }
            },
            StartMapPointCoords = new List<MapCoord> { new(0, 0), new(1, 0) },
            GridWidth = 7,
            GridHeight = 15
        };
    }

    private static SerializableRelicGrabBag BuildGrabBag(int offset)
    {
        return new SerializableRelicGrabBag
        {
            RelicIdLists = new Dictionary<RelicRarity, List<ModelId>>
            {
                [RelicRarity.Common] = Enumerable.Range(offset, Math.Max(1, 20 - offset))
                    .Select(i => new ModelId("RELIC", $"COMMON_{i}"))
                    .ToList(),
                [RelicRarity.Uncommon] = Enumerable.Range(0, 15)
                    .Select(i => new ModelId("RELIC", $"UNCOMMON_{i}"))
                    .ToList(),
                [RelicRarity.Rare] = Enumerable.Range(0, 12)
                    .Select(i => new ModelId("RELIC", $"RARE_{i}"))
                    .ToList()
            }
        };
    }

    private static void TestStorageStatsAndPruneOldest()
    {
        var storage = new FakeModStorageBackend();
        storage.SeedRawBytes("profile1/1000.rrpb", new byte[500]);
        storage.SeedRawBytes("profile1/2000.rrpb", new byte[1200]);
        storage.SeedRawBytes("profile1/3000.rrpb", new byte[800]);
        storage.SeedRawBytes("profile1/4000.rrpb", new byte[1500]);
        storage.SeedRawBytes("profile1/ignore.txt", new byte[999]);

        (int count, long bytes) = RunArchiveStorage.MeasureProfileStorageCore(storage, profileId: 1);
        Assert(count == 4, $"Expected 4 .rrpb files, got {count}");
        Assert(bytes == 4000, $"Expected 4000 bytes, got {bytes}");

        // Delete oldest 2 while protecting 2000 -> should delete 1000 and 3000
        (int deleted, long freed, List<long> deletedStarts) =
            RunArchiveStorage.DeleteOldestArchivesCore(storage, profileId: 1, count: 2, protectedStartTime: 2000);
        Assert(deleted == 2, $"Expected 2 deleted files, got {deleted}");
        Assert(freed == 1300, $"Expected 1300 freed bytes, got {freed}");
        Assert(deletedStarts.SequenceEqual(new long[] { 1000, 3000 }), "Expected 1000 and 3000 to be deleted in oldest-first order");
        Assert(!storage.Exists("profile1/1000.rrpb"), "1000.rrpb should be deleted");
        Assert(storage.Exists("profile1/2000.rrpb"), "Protected 2000.rrpb should remain");
        Assert(!storage.Exists("profile1/3000.rrpb"), "3000.rrpb should be deleted");
        Assert(storage.Exists("profile1/4000.rrpb"), "4000.rrpb should remain");
        Assert(storage.Exists("profile1/ignore.txt"), "Non-.rrpb file must remain untouched");

        (int afterCount, long afterBytes) = RunArchiveStorage.MeasureProfileStorageCore(storage, profileId: 1);
        Assert(afterCount == 2 && afterBytes == 2700, $"Expected 2 files / 2700 bytes after prune, got {afterCount} / {afterBytes}");

        Assert(RunArchiveStorage.FormatBytes(0) == "0 B", "FormatBytes(0) mismatch");
        Assert(RunArchiveStorage.FormatBytes(512) == "512 B", "FormatBytes(512) mismatch");
        Assert(RunArchiveStorage.FormatBytes(1536) == "1.5 KB", "FormatBytes(1536) mismatch");
        Assert(RunArchiveStorage.FormatBytes(2 * 1024 * 1024) == "2 MB", "FormatBytes(2MB) mismatch");

        Console.WriteLine("[PASS] Verified per-profile ModStorage measurement, oldest-X pruning, active-run protection, and byte formatting");
    }

    private static (byte[] Bytes, RunArchive Archive, RunHistory History) CreateSyntheticArchiveBytes(
        long startTime,
        int floorCount,
        bool isImported)
    {
        List<List<MapPointHistoryEntry>> fullMapPointHistory = new()
        {
            new List<MapPointHistoryEntry>(),
            new List<MapPointHistoryEntry>(),
            new List<MapPointHistoryEntry>()
        };

        List<SerializableRun> floors = new();
        for (int floor = 1; floor <= floorCount; floor++)
        {
            int actIdx = floor <= 16 ? 0 : (floor <= 33 ? 1 : 2);
            SerializableRun run = BuildFloorRun(floor, actIdx, fullMapPointHistory);
            run.StartTime = startTime;
            floors.Add(run);
            fullMapPointHistory[actIdx].Add(new MapPointHistoryEntry
            {
                MapPointType = floor % 5 == 0 ? MapPointType.Elite : MapPointType.Monster,
                Rooms = new List<MapPointRoomHistoryEntry>
                {
                    new MapPointRoomHistoryEntry
                    {
                        RoomType = RoomType.Monster,
                        ModelId = new ModelId("ENCOUNTER", "SLIMES_SMALL")
                    }
                },
                PlayerStats = new List<PlayerMapPointHistoryEntry>
                {
                    new PlayerMapPointHistoryEntry
                    {
                        PlayerId = 1uL,
                        CurrentHp = 70 - (floor % 12),
                        MaxHp = 80 + actIdx * 5,
                        CurrentGold = 99 + floor * 15
                    }
                }
            });
        }

        RunArchive archive = RunArchiveCodec.CreateNewArchive(floors[0]);
        archive.IsImported = isImported;
        for (int i = 0; i < floors.Count; i++)
        {
            RunArchiveCodec.UpsertFloor(archive, floors[i], i + 1);
        }

        RunHistory history = new RunHistory
        {
            StartTime = startTime,
            MapPointHistory = fullMapPointHistory
        };
        return (RunArchiveCodec.SerializeCompressed(archive), archive, history);
    }

    private static void TestModStorageMigrationZeroDataLoss()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), $"run_resumer_migration_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);

        try
        {
            // 1. Golden multi-profile parity (profiles 1..3, 50-floor + imported archives)
            var storage1 = new FakeModStorageBackend();
            var profileLegacyDirs = new Dictionary<int, string>();
            var expectedLegacy = new Dictionary<(int ProfileId, string FileName), (byte[] Bytes, byte[] Sha256, RunHistory History, int FloorCount, bool IsImported)>();

            for (int p = 1; p <= 3; p++)
            {
                string dir = Path.Combine(tempRoot, $"golden_p{p}");
                Directory.CreateDirectory(dir);
                profileLegacyDirs[p] = dir;

                for (int idx = 0; idx < 2; idx++)
                {
                    long ts = 1760000000L + p * 1000L + idx * 100L;
                    int floors = (p == 1 && idx == 0) ? 50 : 6 + idx * 4;
                    bool imported = idx == 1;
                    (byte[] bytes, _, RunHistory history) = CreateSyntheticArchiveBytes(ts, floors, imported);
                    string fileName = $"{ts}.rrpb";
                    File.WriteAllBytes(Path.Combine(dir, fileName), bytes);
                    expectedLegacy[(p, fileName)] = (bytes, SHA256.HashData(bytes), history, floors, imported);
                }

                Assert(RunArchiveStorage.MigrateLegacyDirectory(storage1, p, dir), $"Golden migration failed for profile {p}");
            }

            foreach (var ((p, fileName), info) in expectedLegacy)
            {
                string legacyPath = Path.Combine(profileLegacyDirs[p], fileName);
                Assert(File.Exists(legacyPath), $"Legacy file {legacyPath} must not be deleted");
                Assert(SHA256.HashData(File.ReadAllBytes(legacyPath)).SequenceEqual(info.Sha256),
                    $"Legacy file SHA-256 changed for {legacyPath}");

                string key = $"profile{p}/{fileName}";
                byte[]? migratedBytes = storage1.PeekRawBytes(key);
                Assert(migratedBytes != null && migratedBytes.SequenceEqual(info.Bytes),
                    $"Migrated bytes differ from legacy for {key}");

                long startTime = long.Parse(Path.GetFileNameWithoutExtension(fileName));
                Assert(RunArchiveStorage.TryReadArchiveCore(storage1, p, startTime, out RunArchive? decoded) && decoded != null,
                    $"Could not deserialize migrated archive {key}");
                Assert(decoded!.IsImported == info.IsImported, $"IsImported mismatch for {key}");
                Assert(decoded.Floors.Count == info.FloorCount, $"Floor count mismatch for {key}");

                RunArchive originalDecoded = RunArchiveCodec.DeserializeCompressed(info.Bytes);
                for (int f = 1; f <= info.FloorCount; f++)
                {
                    string expectedJson = JsonSerializationUtility.ToJson(RunArchiveCodec.ReconstructRun(originalDecoded, f, info.History));
                    string actualJson = JsonSerializationUtility.ToJson(RunArchiveCodec.ReconstructRun(decoded, f, info.History));
                    Assert(string.Equals(expectedJson, actualJson, StringComparison.Ordinal),
                        $"JSON mismatch on {key} floor {f}");
                }
            }

            for (int p = 1; p <= 3; p++)
            {
                long expectedBytes = expectedLegacy.Where(kv => kv.Key.ProfileId == p).Sum(kv => (long)kv.Value.Bytes.Length);
                (int count, long totalBytes) = RunArchiveStorage.MeasureProfileStorageCore(storage1, p);
                Assert(count == 2 && totalBytes == expectedBytes, $"Profile {p} stats mismatch: {count} / {totalBytes}");
            }

            // 2. Mid-batch write failure + recovery
            string faultDir = Path.Combine(tempRoot, "fault_batch");
            Directory.CreateDirectory(faultDir);
            var batchFiles = new List<(string FileName, byte[] Bytes)>();
            for (int i = 1; i <= 4; i++)
            {
                (byte[] bytes, _, _) = CreateSyntheticArchiveBytes(1770000000L + i, 3, isImported: false);
                string fn = $"{1770000000L + i}.rrpb";
                File.WriteAllBytes(Path.Combine(faultDir, fn), bytes);
                batchFiles.Add((fn, bytes));
            }

            var faultStorage = new FakeModStorageBackend
            {
                ShouldFailWriteBytes = (key, _) => key.EndsWith("1770000002.rrpb", StringComparison.Ordinal)
            };
            Assert(!RunArchiveStorage.MigrateLegacyDirectory(faultStorage, 1, faultDir),
                "Migration should report incomplete when write #2 fails");
            Assert(faultStorage.Exists("profile1/1770000001.rrpb"), "File #1 should be migrated");
            Assert(!faultStorage.Exists("profile1/1770000002.rrpb"), "File #2 should not exist after write failure");
            string? ledgerAfterFail = faultStorage.ReadText("profile1/migration.json");
            Assert(ledgerAfterFail != null && ledgerAfterFail.Contains("1770000001.rrpb") && !ledgerAfterFail.Contains("1770000002.rrpb"),
                "Ledger must record #1 and not #2");

            faultStorage.ShouldFailWriteBytes = null;
            Assert(RunArchiveStorage.MigrateLegacyDirectory(faultStorage, 1, faultDir),
                "Migration recovery should succeed once fault clears");
            foreach (var (fn, bytes) in batchFiles)
            {
                Assert(faultStorage.PeekRawBytes($"profile1/{fn}")!.SequenceEqual(bytes), $"Recovered {fn} mismatch");
                Assert(File.ReadAllBytes(Path.Combine(faultDir, fn)).SequenceEqual(bytes), $"Legacy {fn} modified");
            }

            // 3. Corrupted readback detection + recovery
            var corruptReadStorage = new FakeModStorageBackend
            {
                CorruptReadBytes = (key, buf) =>
                {
                    if (key.EndsWith("1770000002.rrpb", StringComparison.Ordinal) && buf.Length > 0)
                    {
                        buf[0] ^= 0xFF;
                    }
                    return buf;
                }
            };
            Assert(!RunArchiveStorage.MigrateLegacyDirectory(corruptReadStorage, 1, faultDir),
                "Corrupted readback must fail migration");
            string? ledgerAfterCorrupt = corruptReadStorage.ReadText("profile1/migration.json");
            Assert(ledgerAfterCorrupt != null && !ledgerAfterCorrupt.Contains("1770000002.rrpb"),
                "Corrupted readback file must not be recorded in ledger");
            corruptReadStorage.CorruptReadBytes = null;
            Assert(RunArchiveStorage.MigrateLegacyDirectory(corruptReadStorage, 1, faultDir),
                "Migration should recover after readback corruption clears");
            Assert(corruptReadStorage.PeekRawBytes("profile1/1770000002.rrpb")!.SequenceEqual(batchFiles[1].Bytes),
                "Recovered file after readback corruption mismatch");

            // 4. Ledger write crash + reconciliation
            var ledgerCrashStorage = new FakeModStorageBackend
            {
                ShouldFailWriteText = (key, _) => key.EndsWith("migration.json", StringComparison.Ordinal)
            };
            Assert(!RunArchiveStorage.MigrateLegacyDirectory(ledgerCrashStorage, 1, faultDir),
                "Ledger write failure should mark migration incomplete");
            ledgerCrashStorage.ShouldFailWriteText = null;
            Assert(RunArchiveStorage.MigrateLegacyDirectory(ledgerCrashStorage, 1, faultDir),
                "Re-running after ledger crash should reconcile cleanly");
            Assert(ledgerCrashStorage.ReadText("profile1/migration.json")!.Contains("1770000004.rrpb"),
                "Reconciled ledger missing entries");

            // 5. Idempotency & no resurrection after delete/prune
            int writesBeforeIdempotent = ledgerCrashStorage.WriteBytesCalls;
            Assert(RunArchiveStorage.MigrateLegacyDirectory(ledgerCrashStorage, 1, faultDir),
                "Idempotent migration pass should succeed");
            Assert(ledgerCrashStorage.WriteBytesCalls == writesBeforeIdempotent,
                "Second migration pass must perform 0 WriteBytes calls");

            RunArchiveStorage.DeleteArchiveIfExistsCore(ledgerCrashStorage, 1, 1770000001L);
            RunArchiveStorage.DeleteOldestArchivesCore(ledgerCrashStorage, 1, count: 1, protectedStartTime: 1770000004L);
            Assert(!ledgerCrashStorage.Exists("profile1/1770000001.rrpb"), "1770000001 should be deleted");
            Assert(!ledgerCrashStorage.Exists("profile1/1770000002.rrpb"), "1770000002 should be pruned");
            Assert(RunArchiveStorage.MigrateLegacyDirectory(ledgerCrashStorage, 1, faultDir),
                "Post-delete migration pass should succeed");
            Assert(!ledgerCrashStorage.Exists("profile1/1770000001.rrpb"), "Deleted archive must not be resurrected");
            Assert(!ledgerCrashStorage.Exists("profile1/1770000002.rrpb"), "Pruned archive must not be resurrected");

            // 6. Conflict & adversarial inputs (fewer vs more floors, corrupt file, invalid filename)
            string conflictDir = Path.Combine(tempRoot, "conflict_adversarial");
            Directory.CreateDirectory(conflictDir);
            (byte[] legacy5Floors, _, _) = CreateSyntheticArchiveBytes(1780000001L, 5, isImported: false);
            (byte[] existing2Floors, _, _) = CreateSyntheticArchiveBytes(1780000001L, 2, isImported: false);
            (byte[] legacy3Floors, _, _) = CreateSyntheticArchiveBytes(1780000002L, 3, isImported: false);
            (byte[] existing8Floors, _, _) = CreateSyntheticArchiveBytes(1780000002L, 8, isImported: false);
            (byte[] validRun, _, _) = CreateSyntheticArchiveBytes(1780000003L, 4, isImported: true);

            File.WriteAllBytes(Path.Combine(conflictDir, "1780000001.rrpb"), legacy5Floors);
            File.WriteAllBytes(Path.Combine(conflictDir, "1780000002.rrpb"), legacy3Floors);
            File.WriteAllBytes(Path.Combine(conflictDir, "1780000003.rrpb"), validRun);
            File.WriteAllBytes(Path.Combine(conflictDir, "corrupt_999.rrpb"), new byte[] { 1, 2, 3, 4, 5 });
            File.WriteAllBytes(Path.Combine(conflictDir, ".hidden_invalid.rrpb"), validRun);
            File.WriteAllBytes(Path.Combine(conflictDir, new string('a', 70) + ".rrpb"), validRun);

            var conflictStorage = new FakeModStorageBackend();
            conflictStorage.SeedRawBytes("profile1/1780000001.rrpb", existing2Floors);
            conflictStorage.SeedRawBytes("profile1/1780000002.rrpb", existing8Floors);

            Assert(RunArchiveStorage.MigrateLegacyDirectory(conflictStorage, 1, conflictDir),
                "Conflict/adversarial migration pass should succeed");
            Assert(conflictStorage.PeekRawBytes("profile1/1780000001.rrpb")!.SequenceEqual(legacy5Floors),
                "Legacy archive with more floors (5 vs 2) should win");
            Assert(conflictStorage.PeekRawBytes("profile1/1780000002.rrpb")!.SequenceEqual(existing8Floors),
                "Existing ModStorage archive with more floors (8 vs 3) should win");
            Assert(conflictStorage.PeekRawBytes("profile1/1780000003.rrpb")!.SequenceEqual(validRun),
                "Valid archive alongside corrupt/invalid files should still migrate");
            Assert(conflictStorage.Exists("profile1/corrupt_999.rrpb"),
                "Opaque corrupt .rrpb without ModStorage conflict is still preserved safely");
            Assert(!conflictStorage.Exists("profile1/.hidden_invalid.rrpb"),
                "Invalid leading-dot filename must be skipped");
            Assert(!conflictStorage.Exists("profile1/" + new string('a', 70) + ".rrpb"),
                "Over-72-char filename must be skipped");

            Console.WriteLine("[PASS] Verified ModStorage zero-data-loss migration (parity, faults, readback, idempotency, conflicts, adversarial)");
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
        {
            throw new Exception("Assertion failed: " + message);
        }
    }
}
