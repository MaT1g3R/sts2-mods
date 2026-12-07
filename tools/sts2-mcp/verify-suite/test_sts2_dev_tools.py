"""Live Profile 3 verification tests for Sts2DevTools."""

from __future__ import annotations

import os
import unittest

from mcp_client import McpVerifyClient


class Sts2DevToolsVerifyTests(unittest.TestCase):
    client: McpVerifyClient

    @classmethod
    def setUpClass(cls) -> None:
        if cls.client is None:
            raise RuntimeError("McpVerifyClient must be injected by run_suite.py")
        cls.client.ensure_game_running()

    def test_dev_tools_loaded_and_hot_reload_safe(self) -> None:
        cursor = self.client.get_log_cursor()

        mods_info = self.client.call_tool("dev_inspect_mods")
        dt_mod = next((m for m in mods_info.get("mods", []) if m.get("id") == "Sts2DevTools"), None)
        self.assertIsNotNone(dt_mod, "Sts2DevTools must be loaded")
        self.assertEqual(dt_mod.get("state"), "Loaded")
        self.assertTrue(mods_info.get("dev_tools_loaded"), "HotReloadHost should be detected")

        patches = self.client.call_tool(
            "dev_inspect_harmony_patches", {"owner_filter": "com.vmservice.sts2devtools"}
        )
        self.assertGreater(patches.get("count", 0), 0, "Expected Sts2DevTools Harmony patches")

        target_mod = os.environ.get("STS2_VERIFY_HOT_RELOAD_MOD", "").strip()
        if not target_mod:
            non_bridge = [
                m.get("id")
                for m in mods_info.get("dev_mods", [])
                if m.get("id") and m.get("id") != "Sts2McpBridge"
            ]
            if non_bridge:
                target_mod = non_bridge[0]

        if target_mod:
            res = self.client.call_tool(
                "dev_hot_reload",
                {"mod_id": target_mod, "wait_for_generation": True, "timeout_ms": 5000},
            )
            self.assertTrue(res.get("ok"), f"dev_hot_reload({target_mod}) failed: {res}")
            self.assertEqual(res.get("new_errors", []), [])
            prev_gen = res.get("previous_generation")
            cur_gen = res.get("current_generation")
            if prev_gen is not None and cur_gen is not None:
                self.assertGreater(cur_gen, prev_gen)
        else:
            res = self.client.call_tool("dev_hot_reload", {})
            self.assertTrue(res.get("ok"))
            self.assertEqual(res.get("new_errors", []), [])

        self.client.assert_invariants_clean(cursor)
