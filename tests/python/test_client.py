import asyncio
import unittest
from unittest.mock import patch

from remote_arena_game import (
    ActionResult,
    AsyncAgent,
    AsyncRoom,
    Direction,
    GameClient,
    MapDefinition,
    MatchConfiguration,
    Room,
    RoomState,
)
from remote_arena_game.client import _duration


class ClientModelTests(unittest.TestCase):
    def test_map_and_configuration_round_trip_public_json_shape(self) -> None:
        map_definition = MapDefinition(8, 6, ((3, 1),), ((1, 1), (6, 4)))
        self.assertEqual(
            {
                "width": 8,
                "height": 6,
                "obstacles": [{"x": 3, "y": 1}],
                "spawnPoints": [{"x": 1, "y": 1}, {"x": 6, "y": 4}],
            },
            map_definition.to_dict(),
        )
        self.assertEqual(map_definition, MapDefinition.from_dict(map_definition.to_dict()))

        config = MatchConfiguration(movement_cooldown=0.25, idle_timeout=10)
        self.assertEqual(config, MatchConfiguration.from_dict(config.to_dict()))

    def test_room_snapshot_parses_agents_projectiles_and_timer(self) -> None:
        room = {
            "roomId": "room-1",
            "joinCode": "A2BC34",
            "name": "Class",
            "hostStudentId": "student-1",
            "status": "Running",
            "configuration": MatchConfiguration().to_dict(),
        }
        snapshot = {
            "version": 12,
            "tick": 4,
            "remainingTime": "00:02:59.5000000",
            "players": [
                {
                    "id": "student-1",
                    "displayName": "Student",
                    "teamId": None,
                    "position": {"x": 1, "y": 1},
                    "facing": "Up",
                    "isAlive": True,
                    "eliminationReason": None,
                    "shotsFired": 0,
                    "hits": 0,
                    "qualifyingActionCount": 1,
                }
            ],
            "projectiles": [
                {
                    "id": 3,
                    "ownerPlayerId": "student-1",
                    "position": {"x": 1.5, "y": 0.9},
                    "direction": "Up",
                    "speed": 5,
                }
            ],
            "outcome": None,
        }

        result = RoomState.from_dict(room, snapshot)

        self.assertTrue(result.is_running)
        self.assertEqual(4, result.tick)
        self.assertEqual(179.5, result.remaining_time)
        self.assertTrue(result.players[0].is_alive)
        self.assertEqual((1.5, 0.9), result.projectiles[0].position)


class ClientActionTests(unittest.TestCase):
    def test_game_rule_rejection_is_a_result_not_an_exception(self) -> None:
        client = GameClient("http://localhost:8080", "code", "Student")
        client.student_id = "student-1"
        room = Room(client, "room-1", {"joinCode": "A2BC34", "status": "Running"})
        with patch.object(
            client,
            "_request",
            return_value={"success": False, "failureReason": "Cooldown"},
        ) as request:
            result = room.get_agent().move(Direction.LEFT)

        self.assertEqual(ActionResult(False, "Cooldown"), result)
        self.assertEqual("POST", request.call_args.args[0])
        self.assertEqual("/api/v1/rooms/room-1/actions/move", request.call_args.args[1])
        self.assertEqual("Left", request.call_args.args[2]["direction"])
        self.assertEqual(32, len(request.call_args.args[2]["commandId"]))

    def test_async_agent_action_runs_with_asyncio_and_preserves_rejection(self) -> None:
        client = GameClient("http://localhost:8080", "code", "Student")
        client.student_id = "student-1"
        room = Room(client, "room-1", {"joinCode": "A2BC34", "status": "Running"})
        agent = AsyncAgent(client, room)

        with patch.object(
            client,
            "_request",
            return_value={"success": False, "failureReason": "Occupied"},
        ):
            result = asyncio.run(agent.move(Direction.UP))

        self.assertEqual(ActionResult(False, "Occupied"), result)

    def test_async_room_and_agent_is_alive_await_get_state_cleanly(self) -> None:
        client = GameClient("http://localhost:8080", "code", "Student")
        client.student_id = "student-1"
        room = AsyncRoom(client, "room-1", {"joinCode": "A2BC34", "status": "Running"})
        agent = room.get_agent()
        state_payload = {
            "room": {
                "roomId": "room-1",
                "joinCode": "A2BC34",
                "name": "Class",
                "hostStudentId": "student-1",
                "status": "Running",
                "configuration": MatchConfiguration().to_dict(),
            },
            "state": {
                "version": 1,
                "tick": 1,
                "remainingTime": "00:02:59",
                "players": [
                    {
                        "id": "student-1",
                        "displayName": "Student",
                        "teamId": None,
                        "position": {"x": 1, "y": 1},
                        "facing": "Up",
                        "isAlive": True,
                        "eliminationReason": None,
                        "shotsFired": 0,
                        "hits": 0,
                        "qualifyingActionCount": 0,
                    }
                ],
                "projectiles": [],
                "outcome": None,
            },
        }

        with patch.object(client, "_request", return_value=state_payload):
            self.assertTrue(room.is_running)
            self.assertTrue(asyncio.run(agent.is_alive()))
            players = asyncio.run(room.get_players())
            self.assertEqual(1, len(players))
            self.assertEqual("student-1", players[0].id)

    def test_duration_formats_fractional_overflow_and_multi_day_spans(self) -> None:
        self.assertEqual("00:00:01", _duration(0.99999999))
        self.assertEqual("1.01:00:00", _duration(90000))


if __name__ == "__main__":
    unittest.main()
