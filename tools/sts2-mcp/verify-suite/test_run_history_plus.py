"""Live Profile 3 verification tests for RunHistoryPlus."""

from __future__ import annotations

import json
import time
import unittest
from pathlib import Path

from mcp_client import McpVerifyClient


class RunHistoryPlusVerifyTests(unittest.TestCase):
    client: McpVerifyClient

    @classmethod
    def setUpClass(cls) -> None:
        if cls.client is None:
            raise RuntimeError("McpVerifyClient must be injected by run_suite.py")
        cls.client.ensure_game_running()

    def test_run_history_filter_bar_more_filters_and_mod_settings(self) -> None:
        cursor = self.client.get_log_cursor()

        mods_info = self.client.call_tool("dev_inspect_mods")
        rhp_mod = next((m for m in mods_info.get("mods", []) if m.get("id") == "RunHistoryPlus"), None)
        self.assertIsNotNone(rhp_mod, "RunHistoryPlus must be loaded")
        self.assertEqual(rhp_mod.get("state"), "Loaded")

        patches = self.client.call_tool(
            "dev_inspect_harmony_patches", {"owner_filter": "com.vmservice.runhistoryplus"}
        )
        self.assertGreater(patches.get("count", 0), 0, "Expected RunHistoryPlus Harmony patches")

        self.client.ensure_main_menu()
        self.client.call_tool("dev_jump", {"target_type": "submenu", "target_id": "NRunHistory"})

        # Wait up to 3s for RunHistoryPlus async scan to either display runs or reveal the empty state.
        deadline = time.monotonic() + 3.0
        empty_node = None
        while time.monotonic() < deadline:
            seed_node = self.client.find_node(name_filter="RunHistoryPlusSeedHitbox")
            if seed_node is not None and seed_node.get("visible_in_tree"):
                break
            empty_node = self.client.find_node(name_filter="RunHistoryPlusEmptyState")
            if empty_node is not None and empty_node.get("visible_in_tree"):
                break
            time.sleep(0.1)

        if empty_node is not None and empty_node.get("visible_in_tree"):
            self.client.ensure_profile3_run_history(seed="RHPVERIFY01")
            self.client.call_tool("dev_jump", {"target_type": "submenu", "target_id": "NRunHistory"})
            time.sleep(0.5)

        for expected_name in (
            "RunHistoryPlusLeftFilters",
            "RunHistoryPlusRightSort",
            "RunHistoryPlusRunSelectorHolder",
            "MoreFiltersButton",
            "DoubleEndedPlayerSlider",
            "MatchCountLabel",
        ):
            node = self.client.find_node(name_filter=expected_name)
            self.assertIsNotNone(node, f"Missing RunHistoryPlus UI node '{expected_name}'")

        match_node = self.client.find_node(name_filter="MatchCountLabel")
        self.assertIsNotNone(match_node)

        more_btn = self.client.find_node(name_filter="MoreFiltersButton")
        self.assertIsNotNone(more_btn)
        self.client.call_tool("dev_ui_interact", {"action": "click", "node_path": more_btn["path"]})

        overlay = self.client.find_node(name_filter="MoreFiltersOverlay")
        self.assertIsNotNone(overlay, "MoreFiltersOverlay did not mount")
        relic_search = self.client.find_node(name_filter="RelicSearchInput", root_path=overlay["path"])
        self.assertIsNotNone(relic_search, "RelicSearchInput missing inside MoreFiltersOverlay")

        # Close More Filters overlay cleanly.
        self.client.call_tool("dev_ui_interact", {"action": "press_key", "key": "Escape"})

        seed_hitbox = self.client.find_node(name_filter="RunHistoryPlusSeedHitbox")
        self.assertIsNotNone(seed_hitbox, "RunHistoryPlusSeedHitbox missing on populated Run History screen")

        # Verify NModdingScreen + RunHistoryPlusSettingsPanel mounts when clicking RunHistoryPlus row.
        self.client.ensure_main_menu()
        self.client.call_tool("dev_jump", {"target_type": "submenu", "target_id": "NModdingScreen"})
        rows = self.client.find_nodes(type_filter="NModMenuRow")
        rhp_row = next(
            (
                r
                for r in rows
                if any(
                    "Run History Plus" in (lbl.get("text") or "") or "RunHistoryPlus" in (lbl.get("text") or "")
                    for lbl in self.client.find_nodes(name_filter="Title", root_path=r["path"])
                )
            ),
            None,
        )
        self.assertIsNotNone(rhp_row, "RunHistoryPlus row missing in NModdingScreen")
        self.client.call_tool("dev_ui_interact", {"action": "click", "node_path": rhp_row["path"]})
        settings_panel = self.client.find_node(name_filter="RunHistoryPlusSettingsPanel")
        self.assertIsNotNone(settings_panel, "RunHistoryPlusSettingsPanel did not appear when row selected")

        legacy_settings = Path.home() / ".local" / "share" / "SlayTheSpire2" / "run_history_plus_settings.json"
        if legacy_settings.is_file():
            legacy_data = json.loads(legacy_settings.read_text(encoding="utf-8"))
            steam_root = Path.home() / ".local" / "share" / "SlayTheSpire2" / "steam"
            migrated = list(steam_root.rglob("mod_data/runhistoryplus-*/data/settings.json"))
            self.assertTrue(migrated, "Expected settings.json in ModStorage when legacy settings exist")
            migrated_data = json.loads(migrated[0].read_text(encoding="utf-8"))
            self.assertEqual(migrated_data.get("chunk_size"), legacy_data.get("chunk_size"))

        self.client.ensure_main_menu()
        self.client.assert_invariants_clean(cursor)
