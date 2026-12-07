"""Live Profile 3 verification tests for FastStartup."""

from __future__ import annotations

import os
import unittest
from pathlib import Path

from mcp_client import McpVerifyClient


def _resolve_game_dir() -> Path | None:
    if env_dir := os.environ.get("STS2_GAME_DIR"):
        p = Path(env_dir)
        if p.is_dir():
            return p
    for candidate in (
        Path.home() / ".steam" / "steam" / "steamapps" / "common" / "Slay the Spire 2",
        Path.home() / ".local" / "share" / "Steam" / "steamapps" / "common" / "Slay the Spire 2",
    ):
        if candidate.is_dir():
            return candidate
    return None


class FastStartupVerifyTests(unittest.TestCase):
    client: McpVerifyClient

    @classmethod
    def setUpClass(cls) -> None:
        if cls.client is None:
            raise RuntimeError("McpVerifyClient must be injected by run_suite.py")
        cls.client.ensure_game_running()

    def test_fast_startup_loaded_patches_logs_and_immediate_run(self) -> None:
        cursor = self.client.get_log_cursor()

        mods_info = self.client.call_tool("dev_inspect_mods")
        fast_mod = next((m for m in mods_info.get("mods", []) if m.get("id") == "FastStartup"), None)
        self.assertIsNotNone(fast_mod, "FastStartup must be loaded")
        self.assertEqual(fast_mod.get("state"), "Loaded")

        patches = self.client.call_tool("dev_inspect_harmony_patches", {"owner_filter": "com.vmservice.faststartup"})
        self.assertGreater(patches.get("count", 0), 0, "Expected FastStartup Harmony patches")

        logs = self.client.call_tool("dev_read_logs", {"regex": "FastStartup", "max_lines": 50})
        self.assertTrue(logs.get("lines"), "Expected [FastStartup] log lines during boot")

        errors = self.client.call_tool("dev_read_logs", {"level_filter": "ERROR", "regex": "FastStartup", "max_lines": 50})
        self.assertEqual(errors.get("lines", []), [], f"Unexpected FastStartup errors: {errors}")

        if game_dir := _resolve_game_dir():
            override_cfg = game_dir / "override.cfg"
            self.assertTrue(override_cfg.is_file(), f"Expected Sentry override.cfg at {override_cfg}")

        scenario = self.client.call_tool(
            "dev_setup_scenario",
            {
                "character": "IRONCLAD",
                "mode": "standard",
                "seed": "FASTSTART01",
                "fast_mode": "instant",
                "unlock_all": True,
                "encounter_or_event": "FUZZY_WURM_CRAWLER_WEAK",
            },
        )
        self.assertTrue(scenario.get("ok"))
        self.assertEqual(scenario.get("phase"), "CombatPlayerTurn")

        status = self.client.call_tool("get_connection_status")
        self.assertTrue(status["bridge"]["deferred_startup_complete"])
        self.client.assert_invariants_clean(cursor)
