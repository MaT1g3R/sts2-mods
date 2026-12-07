using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Models;
using Sts2McpBridge.Config;
using Sts2McpBridge.Ipc;
using Sts2McpBridge.State;
using Sts2McpBridge.Verify;
using Xunit;

namespace Sts2McpBridge.Tests;

public sealed class Phase2VerifyTests
{
    [Fact]
    public async Task PlayModeForbidsEveryPhase2VerifyMethodEvenOnProfile3()
    {
        BridgeRouter router = CreateRouter(BridgeMode.Play, "secret-token", new ProfileSnapshot(true, 3));
        ConnectionSession session = await AuthenticateAsync(router, "secret-token");

        foreach (string method in Phase2ProtocolGoldenTests.ExpectedPhase2Methods)
        {
            string line = JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 1, method, @params = new { } });
            RpcResponse resp = await router.HandleLineAsync(line, session, CancellationToken.None);
            Assert.Equal(RpcErrorCodes.ModeForbidden, resp.Error?.Code);
        }
    }

    [Theory]
    [InlineData(false, null)]
    [InlineData(true, 1)]
    [InlineData(true, 2)]
    public async Task VerifyModeRejectsEveryPhase2MethodWhenNotOnProfile3(bool initialized, int? profileId)
    {
        BridgeRouter router = CreateRouter(BridgeMode.Verify, "secret-token", new ProfileSnapshot(initialized, profileId));
        ConnectionSession session = await AuthenticateAsync(router, "secret-token");

        foreach (string method in Phase2ProtocolGoldenTests.ExpectedPhase2Methods)
        {
            string line = JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 2, method, @params = new { } });
            RpcResponse resp = await router.HandleLineAsync(line, session, CancellationToken.None);
            Assert.Equal(RpcErrorCodes.WrongProfile, resp.Error?.Code);
        }
    }

    [Fact]
    public void VerifyErrorBufferTracksCapacityLevelAndCursorPagination()
    {
        VerifyErrorBuffer.Stop();
        try
        {
            VerifyErrorBuffer.RecordForTest(LogLevel.Info, "ignored info");
            VerifyErrorBuffer.RecordForTest(LogLevel.Warn, "first warn");
            VerifyErrorBuffer.RecordForTest(LogLevel.Error, "first error");
            VerifyErrorBuffer.RecordForTest(LogLevel.Error, "second error");

            VerifyErrorReadResult all = VerifyErrorBuffer.Read();
            Assert.Equal(3, all.Entries.Count);
            Assert.Equal(3, all.LatestSeq);

            VerifyErrorReadResult errorsOnly = VerifyErrorBuffer.Read(sinceSeq: 2, minLevel: "ERROR");
            Assert.Single(errorsOnly.Entries);
            Assert.Equal("second error", errorsOnly.Entries[0].Message);

            for (int i = 0; i < VerifyErrorBuffer.Capacity + 25; i++)
            {
                VerifyErrorBuffer.RecordForTest(LogLevel.Error, $"overflow-{i}");
            }

            VerifyErrorReadResult bounded = VerifyErrorBuffer.Read(maxEntries: 1000);
            Assert.Equal(VerifyErrorBuffer.Capacity, bounded.Entries.Count);
            Assert.Equal("overflow-25", bounded.Entries[0].Message);
        }
        finally
        {
            VerifyErrorBuffer.Stop();
        }
    }

    [Fact]
    public void SafeSerializeValueHandlesPrimitivesCyclesAndDepthLimits()
    {
        Assert.Null(VerifySceneAndUiService.SafeSerializeValue(null));
        Assert.Equal(42, VerifySceneAndUiService.SafeSerializeValue(42));
        Assert.Equal("hello", VerifySceneAndUiService.SafeSerializeValue("hello"));
        Assert.Equal("CARD.STRIKE", VerifySceneAndUiService.SafeSerializeValue(new ModelId("CARD", "STRIKE")));

        var list = new List<object?>();
        list.Add(list);
        object? serialized = VerifySceneAndUiService.SafeSerializeValue(list);
        var items = Assert.IsType<List<object?>>(serialized);
        Assert.Single(items);
        Assert.Contains("<cycle:", items[0]?.ToString());

        Assert.Equal(Key.Enter, VerifySceneAndUiService.ParseKeyCode("enter"));
        Assert.Equal(Key.Key3, VerifySceneAndUiService.ParseKeyCode("3"));
        Assert.Equal(Key.F9, VerifySceneAndUiService.ParseKeyCode("F9"));
        Assert.Throws<ArgumentException>(() => VerifySceneAndUiService.ParseKeyCode("NotARealKeyName"));
    }

    [Fact]
    public void InspectHarmonyPatchesReturnsStructuredResponseAndFiltersCleanly()
    {
        object res = VerifyDiagnosticsService.InspectHarmonyPatches(typeFilter: "__DefinitelyNoSuchType__", ownerFilter: null);
        string json = JsonSerializer.Serialize(res);
        using JsonDocument doc = JsonDocument.Parse(json);
        Assert.Equal(0, doc.RootElement.GetProperty("count").GetInt32());
        Assert.Empty(doc.RootElement.GetProperty("methods").EnumerateArray());
    }

    [Fact]
    public void RelicSnapshotSerializesHoverTipsWhenPresent()
    {
        var tips = new[] { new HoverTipSnapshot("RelicStats", "Relic Stats", "Strength gained: 3", false, null) };
        var relic = new RelicSnapshot("RELIC.SHURIKEN", "SHURIKEN", "Shuriken", "Uncommon", "Normal", null, "Every 3 attacks...", tips);
        string json = JsonSerializer.Serialize(relic, ProtocolJson.Options);
        using JsonDocument doc = JsonDocument.Parse(json);
        JsonElement tipsEl = doc.RootElement.GetProperty("hover_tips");
        Assert.Equal(1, tipsEl.GetArrayLength());
        Assert.Equal("Strength gained: 3", tipsEl[0].GetProperty("description").GetString());
    }

    [Fact]
    public void CatalogueDetailProjectionOmitsNullFieldsForNamesAndSummary()
    {
        var full = new Sts2McpBridge.Knowledge.CatalogueEntryDto
        {
            Id = "CARD.BASH",
            Entry = "BASH",
            Name = "Bash",
            Description = "Deal 8 damage. Apply 2 Vulnerable.",
            Type = "Attack",
            Rarity = "Basic",
            EnergyCost = "2",
            StarCost = -1,
            Keywords = new[] { "Exhaust" },
        };

        var namesOnly = Sts2McpBridge.Knowledge.CatalogueService.ApplyDetail(full, "names");
        string namesJson = JsonSerializer.Serialize(namesOnly, ProtocolJson.Options);
        using (JsonDocument namesDoc = JsonDocument.Parse(namesJson))
        {
            Assert.Equal("CARD.BASH", namesDoc.RootElement.GetProperty("id").GetString());
            Assert.False(namesDoc.RootElement.TryGetProperty("description", out _));
            Assert.False(namesDoc.RootElement.TryGetProperty("rarity", out _));
        }

        var summary = Sts2McpBridge.Knowledge.CatalogueService.ApplyDetail(full, "summary");
        string summaryJson = JsonSerializer.Serialize(summary, ProtocolJson.Options);
        using (JsonDocument summaryDoc = JsonDocument.Parse(summaryJson))
        {
            Assert.Equal("Attack", summaryDoc.RootElement.GetProperty("type").GetString());
            Assert.Equal("2", summaryDoc.RootElement.GetProperty("energy_cost").GetString());
            Assert.False(summaryDoc.RootElement.TryGetProperty("description", out _));
            Assert.False(summaryDoc.RootElement.TryGetProperty("keywords", out _));
        }

        Assert.Throws<ArgumentException>(() => Sts2McpBridge.Knowledge.CatalogueService.NormalizeDetail("verbose"));
    }

    [Fact]
    public void InspectSceneTreeParamsDeserializesDetailLevel()
    {
        InspectSceneTreeParams? p = JsonSerializer.Deserialize<InspectSceneTreeParams>(
            """{"type_filter":"Button","detail":"paths","include_rects":false}""",
            ProtocolJson.Options);
        Assert.NotNull(p);
        Assert.Equal("paths", p!.Detail);
        Assert.False(p.IncludeRects);
        Assert.Equal("paths", VerifySceneAndUiService.NormalizeSceneDetail(p.Detail));
        Assert.Throws<ArgumentException>(() => VerifySceneAndUiService.NormalizeSceneDetail("unknown"));
    }

    private static async Task<ConnectionSession> AuthenticateAsync(BridgeRouter router, string token)
    {
        var session = new ConnectionSession();
        RpcResponse auth = await router.HandleLineAsync(
            JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 0, method = "system/auth", @params = new { token } }),
            session,
            CancellationToken.None);
        Assert.Null(auth.Error);
        return session;
    }

    private static BridgeRouter CreateRouter(BridgeMode mode, string token, ProfileSnapshot profile)
    {
        return new BridgeRouter(
            mode,
            token,
            pid: 999,
            statusHandler: _ => Task.FromResult(new StatusResult { Connected = true, Mode = mode.ToWireString(), Pid = 999 }),
            shutdownHandler: (save, _) => Task.FromResult(new VerifyShutdownResult { Ok = true, Quitting = true, ProfileId = 3, SaveBeforeQuit = save }),
            profileProvider: () => profile);
    }
}
