"""Live Profile 3 verification tests for Sts2Calculator."""

from __future__ import annotations

import unittest

from mcp_client import McpVerifyClient


class Sts2CalculatorVerifyTests(unittest.TestCase):
    client: McpVerifyClient

    @classmethod
    def setUpClass(cls) -> None:
        if cls.client is None:
            raise RuntimeError("McpVerifyClient must be injected by run_suite.py")
        cls.client.ensure_game_running()

    def test_calculator_panel_eval_input_guard_and_anim_hide(self) -> None:
        cursor = self.client.get_log_cursor()

        mods_info = self.client.call_tool("dev_inspect_mods")
        calc_mod = next((m for m in mods_info.get("mods", []) if m.get("id") == "Sts2Calculator"), None)
        self.assertIsNotNone(calc_mod, "Sts2Calculator must be loaded")
        self.assertEqual(calc_mod.get("state"), "Loaded")

        scenario = self.client.call_tool(
            "dev_setup_scenario",
            {
                "character": "IRONCLAD",
                "mode": "standard",
                "seed": "CALCVERIFY01",
                "fast_mode": "instant",
                "unlock_all": True,
                "encounter_or_event": "FUZZY_WURM_CRAWLER_WEAK",
            },
        )
        self.assertEqual(scenario.get("phase"), "CombatPlayerTurn")

        btn = self.client.find_node(name_filter="CalculatorTopBarButton")
        self.assertIsNotNone(btn, "CalculatorTopBarButton not found in NTopBar")

        self.client.call_tool("dev_ui_interact", {"action": "hover", "node_path": btn["path"], "wait_for_idle": True})
        self.client.call_tool("dev_ui_interact", {"action": "click", "node_path": btn["path"], "wait_for_idle": True})

        panel = self.client.find_node(name_filter="Sts2CalculatorPanel")
        self.assertIsNotNone(panel, "Sts2CalculatorPanel not found after clicking button")
        panel_props = self.client.call_tool(
            "dev_read_node_property", {"node_path": panel["path"], "member_names": ["Visible"]}
        )
        self.assertTrue(panel_props["values"].get("Visible"), "Sts2CalculatorPanel should be visible")

        input_node = self.client.find_node(name_filter="CalculatorExpressionInput", root_path=panel["path"])
        self.assertIsNotNone(input_node, "CalculatorExpressionInput not found inside panel")

        self.client.call_tool(
            "dev_ui_interact",
            {
                "action": "type_text",
                "node_path": input_node["path"],
                "text": "2 * 4 + 8",
                "submit": True,
            },
        )

        # Verify evaluated result label ("16") inside Sts2CalculatorPanel.
        panel_labels = self.client.find_nodes(type_filter="Label", root_path=panel["path"])
        label_texts = [n.get("text") for n in panel_labels if n.get("text")]
        self.assertIn("16", label_texts, f"Expected evaluated result '16' in calculator labels, got {label_texts}")

        # Verify PlayerHandInputGuardPatch: pressing '1' while input focused must not play a card.
        before_state = self.client.call_tool("get_game_state")
        before_hand = len(before_state["combat"]["hand"])
        before_energy = before_state["player"]["energy"]

        self.client.call_tool("dev_ui_interact", {"action": "press_key", "key": "1"})

        after_state = self.client.call_tool("get_game_state")
        self.assertEqual(len(after_state["combat"]["hand"]), before_hand)
        self.assertEqual(after_state["player"]["energy"], before_energy)

        # Open pause menu -> TopBar.AnimHide closes calculator panel.
        pause_btn = self.client.find_node(type_filter="NTopBarPauseButton")
        self.assertIsNotNone(pause_btn, "NTopBarPauseButton not found in NTopBar")
        self.client.call_tool("dev_ui_interact", {"action": "click", "node_path": pause_btn["path"], "wait_for_idle": True})
        panel_hidden = self.client.call_tool(
            "dev_read_node_property", {"node_path": panel["path"], "member_names": ["Visible"]}
        )
        self.assertFalse(panel_hidden["values"].get("Visible"), "Sts2CalculatorPanel should hide on TopBar AnimHide")

        # Close pause menu cleanly.
        self.client.call_tool("close_capstone", {"wait_for_idle": True})
        self.client.assert_invariants_clean(cursor)
