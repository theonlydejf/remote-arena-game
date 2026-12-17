import unittest
from unittest.mock import patch

from examples.python.tutorials.common import read_setting


class ExampleSettingsTests(unittest.TestCase):
    def test_environment_value_does_not_prompt(self):
        with patch.dict("os.environ", {"ARENA_TEST": " classroom "}), patch("builtins.input") as prompt:
            self.assertEqual("classroom", read_setting("ARENA_TEST", "Room"))
        prompt.assert_not_called()

    def test_missing_optional_value_accepts_default(self):
        with patch.dict("os.environ", {"ARENA_TEST": "  "}), patch("builtins.input", return_value=""):
            self.assertEqual("localhost", read_setting("ARENA_TEST", "Server", "localhost"))

    def test_required_value_reprompts_and_eof_fails(self):
        with patch.dict("os.environ", {}, clear=True), patch("builtins.input", side_effect=[" ", " code "]):
            self.assertEqual("code", read_setting("ARENA_TEST", "Code"))
        with patch.dict("os.environ", {}, clear=True), patch("builtins.input", side_effect=EOFError):
            with self.assertRaisesRegex(RuntimeError, "No console input available for ARENA_TEST"):
                read_setting("ARENA_TEST", "Code")
