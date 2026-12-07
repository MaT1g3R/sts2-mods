#!/usr/bin/env python3
"""Runner for sts2-mods automated MCP verification harnesses."""

from __future__ import annotations

import argparse
import sys
import unittest
from pathlib import Path

SUITE_DIR = Path(__file__).resolve().parent
if str(SUITE_DIR) not in sys.path:
    sys.path.insert(0, str(SUITE_DIR))

from mcp_client import McpVerifyClient  # noqa: E402
from test_fast_startup import FastStartupVerifyTests  # noqa: E402
from test_mcp_client_unit import McpClientUnitTests  # noqa: E402
from test_run_history_plus import RunHistoryPlusVerifyTests  # noqa: E402
from test_run_resumer import RunResumerVerifyTests  # noqa: E402
from test_sts2_calculator import Sts2CalculatorVerifyTests  # noqa: E402
from test_sts2_dev_tools import Sts2DevToolsVerifyTests  # noqa: E402

MOD_CLASSES = {
    "fast_startup": FastStartupVerifyTests,
    "calculator": Sts2CalculatorVerifyTests,
    "run_history_plus": RunHistoryPlusVerifyTests,
    "run_resumer": RunResumerVerifyTests,
    "dev_tools": Sts2DevToolsVerifyTests,
}


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description="Run sts2-mods MCP verification test suites.")
    parser.add_argument("--offline", action="store_true", help="Run only offline unit tests (no STS2 needed).")
    parser.add_argument(
        "--mods",
        default="all",
        help="Comma-separated mod keys (fast_startup,calculator,run_history_plus,run_resumer,dev_tools) or 'all'.",
    )
    parser.add_argument("--url", default=None, help="Optional Streamable HTTP MCP URL (overrides STS2_MCP_URL).")
    parser.add_argument("--keep-running", action="store_true", help="Keep STS2 running if this suite launched it.")
    parser.add_argument("-v", "--verbose", action="store_true", help="Verbose unittest output.")
    args = parser.parse_args(argv)

    loader = unittest.TestLoader()
    verbosity = 2 if args.verbose else 1

    if args.offline:
        suite = loader.loadTestsFromTestCase(McpClientUnitTests)
        res = unittest.TextTestRunner(verbosity=verbosity).run(suite)
        return 0 if res.wasSuccessful() else 1

    if args.mods.strip().lower() == "all":
        selected_keys = list(MOD_CLASSES.keys())
    else:
        selected_keys = [k.strip().lower() for k in args.mods.split(",") if k.strip()]
        unknown = [k for k in selected_keys if k not in MOD_CLASSES]
        if unknown:
            print(f"Unknown mod key(s): {unknown}. Valid: {list(MOD_CLASSES.keys())}", file=sys.stderr)
            return 2

    with McpVerifyClient(url=args.url) as client:
        try:
            suite = unittest.TestSuite()
            for key in selected_keys:
                cls = MOD_CLASSES[key]
                cls.client = client
                suite.addTests(loader.loadTestsFromTestCase(cls))
            res = unittest.TextTestRunner(verbosity=verbosity).run(suite)
            return 0 if res.wasSuccessful() else 1
        finally:
            if not args.keep_running:
                client.shutdown_if_owned()


if __name__ == "__main__":
    raise SystemExit(main())
