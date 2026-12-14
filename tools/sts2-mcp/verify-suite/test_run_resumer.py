"""Live Profile 3 verification tests for RunResumer."""

from __future__ import annotations

import hashlib
import json
import os
import time
import unittest
from pathlib import Path

from mcp_client import McpVerifyClient


def _sts2_steam_root() -> Path:
    return Path.home() / ".local" / "share" / "SlayTheSpire2" / "steam"


def _find_profile3_run_resumer_archive() -> Path | None:
    base = _sts2_steam_root()
    if not base.is_dir():
        return None
    for rrpb in base.rglob("mod_data/runresumer-*/data/profile3/*.rrpb"):
        if rrpb.is_file():
            return rrpb
    for rrpb in base.rglob("profile3/**/run_resumer/*.rrpb"):
        if rrpb.is_file():
            return rrpb
    return None


def _collect_legacy_profile3_archives() -> dict[str, tuple[str, bool]]:
    base = _sts2_steam_root()
    if not base.is_dir():
        return {}
    result: dict[str, tuple[str, bool]] = {}
    for rrpb in base.rglob("profile3/**/run_resumer/*.rrpb"):
        if rrpb.is_file():
            history_file = rrpb.parent.parent / "saves" / "history" / f"{rrpb.stem}.run"
            digest = hashlib.sha256(rrpb.read_bytes()).hexdigest()
            result[rrpb.name] = (digest, history_file.is_file())
    return result


class RunResumerVerifyTests(unittest.TestCase):
    client: McpVerifyClient

    @classmethod
    def setUpClass(cls) -> None:
        if cls.client is None:
            raise RuntimeError("McpVerifyClient must be injected by run_suite.py")
        cls.client.ensure_game_running()

    def test_run_resumer_capture_right_click_replay_and_share_controls(self) -> None:
        cursor = self.client.get_log_cursor()

        mods_info = self.client.call_tool("dev_inspect_mods")
        rr_mod = next((m for m in mods_info.get("mods", []) if m.get("id") == "RunResumer"), None)
        self.assertIsNotNone(rr_mod, "RunResumer must be loaded")
        self.assertEqual(rr_mod.get("state"), "Loaded")

        patches = self.client.call_tool("dev_inspect_harmony_patches", {"owner_filter": "com.vmservice.runresumer"})
        self.assertGreater(patches.get("count", 0), 0, "Expected RunResumer Harmony patches")

        legacy_hashes_before = _collect_legacy_profile3_archives()

        # Ensure at least one real Profile 3 run with .rrpb snapshot exists.
        if _find_profile3_run_resumer_archive() is None:
            self.client.ensure_profile3_run_history(seed="RRVERIFY01")

        self.client.ensure_main_menu()
        self.client.call_tool("dev_jump", {"target_type": "submenu", "target_id": "NRunHistory"})
        time.sleep(0.4)

        if legacy_hashes_before:
            base = _sts2_steam_root()
            ledger_paths = [
                p for p in base.rglob("mod_data/runresumer-*/data/profile3/migration.json") if p.is_file()
            ]
            self.assertTrue(ledger_paths, "Expected profile3/migration.json in ModStorage")
            ledger = json.loads(ledger_paths[0].read_text(encoding="utf-8"))

            migrated_by_name = {
                p.name: hashlib.sha256(p.read_bytes()).hexdigest()
                for p in base.rglob("mod_data/runresumer-*/data/profile3/*.rrpb")
                if p.is_file()
            }
            for name, (digest, has_history) in legacy_hashes_before.items():
                self.assertIn(name, ledger, f"Legacy archive {name} missing from migration.json ledger")
                self.assertEqual(
                    ledger[name].get("sha256"),
                    digest,
                    f"Migration ledger SHA-256 mismatch for {name}",
                )
                if has_history:
                    self.assertIn(name, migrated_by_name, f"Non-orphan legacy archive {name} missing from ModStorage")
                    self.assertEqual(migrated_by_name[name], digest, f"Migrated archive {name} SHA-256 mismatch")

            legacy_hashes_after = _collect_legacy_profile3_archives()
            self.assertEqual(legacy_hashes_after, legacy_hashes_before, "Legacy archives must remain untouched")

        share_controls = self.client.find_node(name_filter="RunResumerShareControls")
        self.assertIsNotNone(share_controls, "RunResumerShareControls missing on NRunHistory")

        delete_btn = self.client.find_node(name_filter="DeleteButton", root_path=share_controls["path"])
        export_btn = self.client.find_node(name_filter="ExportButton", root_path=share_controls["path"])
        import_btn = self.client.find_node(name_filter="ImportButton", root_path=share_controls["path"])
        self.assertIsNotNone(delete_btn)
        self.assertIsNotNone(export_btn)
        self.assertIsNotNone(import_btn)
        self.assertTrue(import_btn.get("is_enabled"), "ImportButton should be enabled")
        self.assertFalse(delete_btn.get("is_enabled"), "DeleteButton should be disabled for non-imported runs")

        for _ in range(10):
            if export_btn.get("is_enabled"):
                break
            self.client.call_tool("dev_ui_interact", {"action": "press_key", "key": "Left"})
            time.sleep(0.3)
            export_btn = self.client.find_node(name_filter="ExportButton", root_path=share_controls["path"])
        self.assertTrue(
            export_btn.get("is_enabled"),
            "Expected at least one replayable singleplayer run with RunResumer snapshots",
        )

        # Hover first so NClickableControl.IsFocused is true, then right-click an NMapPointHistoryEntry to launch replay.
        entries = self.client.find_nodes(type_filter="NMapPointHistoryEntry")
        if not entries:
            self.client.ensure_profile3_run_history(seed="RRVERIFY02")
            self.client.call_tool("dev_jump", {"target_type": "submenu", "target_id": "NRunHistory"})
            time.sleep(0.4)
            entries = self.client.find_nodes(type_filter="NMapPointHistoryEntry")

        self.assertTrue(entries, "Expected at least one NMapPointHistoryEntry to launch RunResumer replay")
        visible_entries = [e for e in entries if e.get("visible_in_tree") and e.get("is_enabled")]
        target_entry = visible_entries[0] if visible_entries else entries[0]

        self.client.call_tool("dev_ui_interact", {"action": "hover", "node_path": target_entry["path"]})
        self.client.call_tool("dev_ui_interact", {"action": "right_click", "node_path": target_entry["path"]})
        self.client.call_tool("wait_for_state", {"until": "room", "timeout_ms": 15000})

        full_state = self.client.call_tool("dev_inspect_state_full")
        self.assertTrue(
            full_state["fair_play"].get("is_replay_session"),
            f"Expected is_replay_session=true during RunResumer replay, got {full_state['fair_play']}",
        )
        self.assertFalse(
            full_state["save_manager"].get("should_save"),
            "RunResumer replay must keep ShouldSave == false",
        )

        indicator = self.client.find_node(name_filter="RunResumerIndicator")
        self.assertIsNotNone(indicator, "RunResumerIndicator missing from NTopBar during replay")

        # Die in replay -> RunResumer returns directly to NRunHistory without mutating saves.
        self.client.call_tool("dev_combat_control", {"action": "die", "wait_for_idle": True, "timeout_ms": 15000})
        after_replay = self.client.call_tool("wait_for_state", {"phases": ["Submenu", "MainMenu"], "timeout_ms": 15000})
        self.assertIn(after_replay.get("phase"), ("Submenu", "MainMenu"))

        # Optional zip drop test if user provides STS2_VERIFY_RUNRESUMER_ZIP.
        if zip_path := os.environ.get("STS2_VERIFY_RUNRESUMER_ZIP"):
            if Path(zip_path).is_file():
                self.client.call_tool(
                    "dev_ui_interact",
                    {"action": "drop_files", "file_paths": [zip_path], "wait_for_idle": True},
                )

        self.client.ensure_main_menu()
        self.client.assert_invariants_clean(cursor)
