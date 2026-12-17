"""Shared connection setup for the tutorial examples."""

import os


def read_setting(variable, label, default=None):
    value = os.environ.get(variable, "").strip()
    if value:
        return value

    while True:
        prompt = f"{label} [{default}]: " if default is not None else f"{label}: "
        try:
            value = input(prompt).strip()
        except EOFError as error:
            raise RuntimeError(f"No console input available for {variable}.") from error
        if value:
            return value
        if default is not None:
            return default
        print(f"{label} is required.")


def read_connection_settings(default_server_url="http://localhost:3000"):
    """Read environment overrides and prompt for any missing settings."""
    server_url = read_setting("ARENA_SERVER_URL", "Server address", default_server_url)
    student_code = read_setting("ARENA_STUDENT_CODE", "Student access code")
    room_code = read_setting("ARENA_ROOM_CODE", "Room code")
    display_name = read_setting("ARENA_DISPLAY_NAME", "Display name", "Python learner")

    return server_url, student_code, room_code, display_name
