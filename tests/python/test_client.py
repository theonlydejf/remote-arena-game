import asyncio
import unittest
from types import SimpleNamespace
from unittest.mock import patch

from remote_arena_game import (
    ActionResult,
    Agent,
    AsyncAgent,
    AsyncRoom,
    Direction,
    GameClient,
    MapDefinition,
    MatchConfiguration,
    Room,
    RoomState,
)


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

        self.assertFalse(MatchConfiguration.from_dict({}).allow_tile_sharing)
        config = MatchConfiguration(movement_cooldown=0.25, idle_timeout=10, allow_tile_sharing=True)
        self.assertTrue(config.to_dict()["allowTileSharing"])
        self.assertEqual(config, MatchConfiguration.from_dict(config.to_dict()))

    def test_room_snapshot_parses_agents_projectiles_and_timer(self) -> None:
        room = {
            "roomId": "room-1",
            "joinCode": "A2BC34",
            "name": "Class",
            "hostStudentId": "student-1",
            "status": "Running",
            "configuration": MatchConfiguration().to_dict(),
            "activeMatchId": "match-1",
        }
        snapshot = {
            "version": 12,
            "status": "Running",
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
        self.assertEqual("Running", result.match_status)
        self.assertEqual("match-1", result.active_match_id)
        self.assertEqual(4, result.tick)
        self.assertEqual(179.5, result.remaining_time)
        self.assertTrue(result.players[0].is_alive)
        self.assertEqual((1.5, 0.9), result.projectiles[0].position)
        self.assertIsNone(RoomState.from_dict(room).match_status)

        for invalid in ("invalid", None, float("nan")):
            with self.subTest(invalid=invalid), self.assertRaises(ValueError):
                RoomState.from_dict(room, {"remainingTime": invalid})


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


class RoomReadinessTests(unittest.TestCase):
    def test_practice_control_updates_selected_level_for_sync_and_async_clients(self) -> None:
        client = GameClient("http://localhost:8080", "code", "Student")
        for room_type in (Room, AsyncRoom):
            room = room_type(client, "room-1", {"practiceLevel": "Turret"})
            with patch.object(client, "_request", return_value={"room": {"practiceLevel": "Patrol"}}) as request:
                result = room.stop_match()
                self.assertIs(room, asyncio.run(result) if room_type is AsyncRoom else result)
                request.assert_called_once_with("POST", "/api/v1/rooms/room-1/stop")
                self.assertEqual("Patrol", room.practice_level)
            with patch.object(client, "_request", return_value={"practiceLevel": "FixedTarget"}) as request:
                result = room.retry_practice()
                self.assertIs(room, asyncio.run(result) if room_type is AsyncRoom else result)
                request.assert_called_once_with("POST", "/api/v1/rooms/room-1/retry")
                self.assertEqual("FixedTarget", room.practice_level)

    def test_set_ready_sends_request_and_updates_room(self) -> None:
        client = GameClient("http://localhost:8080", "code", "Student")
        room = Room(client, "room-1", {"joinCode": "OLD"})
        with patch.object(client, "_request", return_value={"joinCode": "NEW"}) as request:
            self.assertIs(room, room.set_ready(False))
        request.assert_called_once_with("PUT", "/api/v1/rooms/room-1/ready", {"isReady": False})
        self.assertEqual("NEW", room.join_code)


class BlockingActionTests(unittest.TestCase):
    def setUp(self) -> None:
        self.client = GameClient("http://localhost:8080", "code", "Student")
        self.client.student_id = "student-1"
        self.room = Room(self.client, "room-1", {"joinCode": "A2BC34"})
        self.agent = Agent(self.client, self.room)

    def state(self, remaining: float, *, match_id: str = "match-1", alive: bool = True):
        return SimpleNamespace(
            active_match_id=match_id,
            configuration=MatchConfiguration(
                movement_cooldown=0.2, rotation_cooldown=0.1, shooting_cooldown=0.5
            ),
            is_running=True,
            match_status="Running",
            remaining_time=remaining,
            players=[SimpleNamespace(id="student-1", is_alive=alive)],
        )

    def test_waits_for_each_action_cooldown_in_simulation_time(self) -> None:
        for action, expected_sleeps in (
            (lambda: self.agent.move_blocking(Direction.UP), 2),
            (lambda: self.agent.rotate_blocking(Direction.RIGHT), 2),
            (self.agent.shoot_blocking, 2),
        ):
            with self.subTest(action=action), \
                    patch.object(Room, "get_state", side_effect=[
                        self.state(30), self.state(29.9), self.state(29.85), self.state(29.3)
                    ]), \
                    patch.object(self.agent, "_action", return_value=ActionResult(True)) as request, \
                    patch("remote_arena_game.client.time.sleep") as sleep:
                self.assertTrue(action().success)
                self.assertEqual(expected_sleeps, sleep.call_count)
                request.assert_called_once()

    def test_rejection_returns_without_waiting(self) -> None:
        rejected = ActionResult(False, "Cooldown")
        with patch.object(Room, "get_state", return_value=self.state(30)) as state, \
                patch.object(self.agent, "_action", return_value=rejected), \
                patch("remote_arena_game.client.time.sleep") as sleep:
            self.assertEqual(rejected, self.agent.move_blocking(Direction.UP))
        state.assert_called_once()
        sleep.assert_not_called()

    def test_match_change_or_elimination_after_acceptance_is_explicit(self) -> None:
        for final_state in (self.state(29.9, match_id="new-match"), self.state(29.9, alive=False)):
            with self.subTest(final_state=final_state), \
                    patch.object(Room, "get_state", side_effect=[self.state(30), final_state]), \
                    patch.object(self.agent, "_action", return_value=ActionResult(True)):
                with self.assertRaisesRegex(RuntimeError, "Action was accepted"):
                    self.agent.shoot_blocking()

    def test_invalid_remaining_time_does_not_confirm_cooldown(self) -> None:
        with patch.object(Room, "get_state", side_effect=[self.state(30), self.state(float("nan"))]), \
                patch.object(self.agent, "_action", return_value=ActionResult(True)):
            with self.assertRaisesRegex(RuntimeError, "Action was accepted"):
                self.agent.shoot_blocking()

    def test_zero_cooldown_returns_without_sleep(self) -> None:
        state = self.state(30)
        state.configuration = MatchConfiguration(movement_cooldown=0)
        with patch.object(Room, "get_state", return_value=state), \
                patch.object(self.agent, "_action", return_value=ActionResult(True)), \
                patch("remote_arena_game.client.time.sleep") as sleep:
            self.assertTrue(self.agent.move_blocking(Direction.UP).success)
        sleep.assert_not_called()

    def test_async_blocking_action_uses_the_same_wait(self) -> None:
        agent = AsyncAgent(self.client, self.room)
        with patch.object(Room, "get_state", side_effect=[
            self.state(30), self.state(29.9), self.state(29.3)
        ]), patch.object(agent, "_action", return_value=ActionResult(True)), \
                patch("remote_arena_game.client.time.sleep") as sleep:
            result = asyncio.run(agent.move_blocking_async(Direction.UP))
        self.assertTrue(result.success)
        sleep.assert_called_once_with(0.25)


if __name__ == "__main__":
    unittest.main()
