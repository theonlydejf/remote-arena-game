"""Synchronous and asynchronous Python SDK for the versioned arena API."""

from __future__ import annotations

import asyncio
import json
import math
import secrets
import time
import urllib.error
import urllib.request
from dataclasses import dataclass
from enum import Enum
from typing import Any, Callable, Mapping


class Direction(str, Enum):
    """Cardinal direction; Y increases down the arena."""

    UP = "Up"
    RIGHT = "Right"
    DOWN = "Down"
    LEFT = "Left"


@dataclass(frozen=True, slots=True)
class ActionResult:
    """Authoritative action acceptance or ordinary game-rule rejection."""

    success: bool
    failure_reason: str | None = None


@dataclass(frozen=True, slots=True)
class MapDefinition:
    """Public arena dimensions and the cells that contain obstacles and spawn points."""

    width: int
    height: int
    obstacles: tuple[tuple[int, int], ...] = ()
    spawn_points: tuple[tuple[int, int], ...] = ()

    @classmethod
    def from_dict(cls, data: Mapping[str, Any]) -> MapDefinition:
        """Parse the public map representation."""
        return cls(
            width=int(data["width"]),
            height=int(data["height"]),
            obstacles=tuple(_position(position) for position in data.get("obstacles", [])),
            spawn_points=tuple(_position(position) for position in data.get("spawnPoints", [])),
        )

    def to_dict(self) -> dict[str, Any]:
        """Convert to the API's JSON-compatible map schema."""
        return {
            "width": self.width,
            "height": self.height,
            "obstacles": [{"x": x, "y": y} for x, y in self.obstacles],
            "spawnPoints": [{"x": x, "y": y} for x, y in self.spawn_points],
        }


@dataclass(frozen=True, slots=True)
class MatchConfiguration:
    """Configurable room rules; server-side validation remains authoritative."""

    game_mode: str = "FreeForAll"
    maximum_players: int = 16
    match_time_limit: float = 180.0
    movement_cooldown: float = 0.2
    rotation_cooldown: float = 0.1
    shooting_cooldown: float = 0.5
    idle_timeout: float = 10.0
    projectile_speed: float = 5.0
    friendly_fire: bool = False
    allow_tile_sharing: bool = False

    def to_dict(self) -> dict[str, Any]:
        """Convert the settings to the server's JSON representation."""
        return {
            "gameMode": self.game_mode,
            "maximumPlayers": self.maximum_players,
            "matchTimeLimit": _duration(self.match_time_limit),
            "movementCooldown": _duration(self.movement_cooldown),
            "rotationCooldown": _duration(self.rotation_cooldown),
            "shootingCooldown": _duration(self.shooting_cooldown),
            "idleTimeout": _duration(self.idle_timeout),
            "projectileSpeed": self.projectile_speed,
            "friendlyFire": self.friendly_fire,
            "allowTileSharing": self.allow_tile_sharing,
        }

    @classmethod
    def from_dict(cls, data: Mapping[str, Any]) -> MatchConfiguration:
        """Parse server-validated settings."""
        return cls(
            game_mode=str(data.get("gameMode", "FreeForAll")),
            maximum_players=int(data.get("maximumPlayers", 16)),
            match_time_limit=_seconds(data.get("matchTimeLimit", "00:03:00")),
            movement_cooldown=_seconds(data.get("movementCooldown", "00:00:00.2000000")),
            rotation_cooldown=_seconds(data.get("rotationCooldown", "00:00:00.1000000")),
            shooting_cooldown=_seconds(data.get("shootingCooldown", "00:00:00.5000000")),
            idle_timeout=_seconds(data.get("idleTimeout", "00:00:10")),
            projectile_speed=float(data.get("projectileSpeed", 5)),
            friendly_fire=bool(data.get("friendlyFire", False)),
            allow_tile_sharing=bool(data.get("allowTileSharing", False)),
        )


@dataclass(frozen=True, slots=True)
class Player:
    """Agent state included in a consistent public game snapshot."""

    id: str
    display_name: str
    team_id: str | None
    position: tuple[int, int]
    facing: Direction
    is_alive: bool
    elimination_reason: str | None
    shots_fired: int
    hits: int
    qualifying_action_count: int

    @classmethod
    def from_dict(cls, data: Mapping[str, Any]) -> Player:
        """Parse an agent from a game snapshot."""
        return cls(
            id=str(data["id"]),
            display_name=str(data["displayName"]),
            team_id=data.get("teamId"),
            position=_position(data["position"]),
            facing=Direction(str(data["facing"])),
            is_alive=bool(data["isAlive"]),
            elimination_reason=data.get("eliminationReason"),
            shots_fired=int(data["shotsFired"]),
            hits=int(data["hits"]),
            qualifying_action_count=int(data["qualifyingActionCount"]),
        )


@dataclass(frozen=True, slots=True)
class Projectile:
    """Continuous projectile position and authoritative direction."""

    id: int
    owner_player_id: str
    position: tuple[float, float]
    direction: Direction
    speed: float

    @classmethod
    def from_dict(cls, data: Mapping[str, Any]) -> Projectile:
        """Parse an active projectile from a game snapshot."""
        position = data["position"]
        return cls(
            id=int(data["id"]),
            owner_player_id=str(data["ownerPlayerId"]),
            position=(float(position["x"]), float(position["y"])),
            direction=Direction(str(data["direction"])),
            speed=float(data["speed"]),
        )


@dataclass(frozen=True, slots=True)
class RoomState:
    """Room details plus an optional immutable public match snapshot.

    ``status`` is the room lifecycle status; ``match_status`` is the
    simulation status, or None before a match snapshot is available.
    """

    room_id: str
    join_code: str
    name: str
    host_student_id: str
    status: str
    configuration: MatchConfiguration
    players: tuple[Player, ...]
    state_version: int | None = None
    tick: int | None = None
    remaining_time: float | None = None
    projectiles: tuple[Projectile, ...] = ()
    outcome: Mapping[str, Any] | None = None
    server_timestamp: str | None = None
    match_status: str | None = None
    active_match_id: str | None = None
    practice_level: str | None = None

    @property
    def is_running(self) -> bool:
        """Whether the room currently has an active match."""
        return self.status == "Running"

    @classmethod
    def from_dict(
        cls,
        room: Mapping[str, Any],
        state: Mapping[str, Any] | None = None,
        server_timestamp: str | None = None,
    ) -> RoomState:
        """Parse the room view and optional match snapshot returned by the API."""
        snapshot = state or {}
        return cls(
            room_id=str(room["roomId"]),
            join_code=str(room["joinCode"]),
            name=str(room["name"]),
            host_student_id=str(room["hostStudentId"]),
            status=str(room["status"]),
            configuration=MatchConfiguration.from_dict(room["configuration"]),
            players=tuple(Player.from_dict(player) for player in snapshot.get("players", [])),
            state_version=int(snapshot["version"]) if "version" in snapshot else None,
            tick=int(snapshot["tick"]) if "tick" in snapshot else None,
            remaining_time=_seconds(snapshot["remainingTime"]) if "remainingTime" in snapshot else None,
            projectiles=tuple(Projectile.from_dict(item) for item in snapshot.get("projectiles", [])),
            outcome=snapshot.get("outcome"),
            server_timestamp=server_timestamp,
            match_status=str(snapshot["status"]) if snapshot.get("status") is not None else None,
            active_match_id=str(room["activeMatchId"]) if room.get("activeMatchId") is not None else None,
            practice_level=room.get("practiceLevel"),
        )


class ClientError(Exception):
    """Structured HTTP/API error; a rejected game action is not an exception."""

    def __init__(self, status_code: int, code: str, message: str) -> None:
        super().__init__(message)
        self.status_code = status_code
        self.code = code


class GameTransportError(Exception):
    """Network, timeout, or malformed-response error while talking to the API."""


class GameClient:
    """Synchronous client facade for student identity, rooms, maps, and agents.

    The access code is exchanged for a short-lived bearer token on first use.
    Student codes and bearer tokens are never written to logs.
    """

    def __init__(
        self,
        server_url: str,
        student_code: str,
        display_name: str,
        *,
        timeout: float = 10.0,
    ) -> None:
        if not server_url.startswith(("http://", "https://")):
            raise ValueError("server_url must be an absolute HTTP or HTTPS URL")
        if not student_code.strip() or not display_name.strip():
            raise ValueError("student_code and display_name are required")
        if timeout <= 0:
            raise ValueError("timeout must be positive")
        self._base_url = server_url.rstrip("/")
        self._student_code = student_code
        self.display_name = display_name
        self.timeout = timeout
        self.student_id: str | None = None
        self._access_token: str | None = None

    def create_room(
        self,
        name: str,
        *,
        configuration: MatchConfiguration | None = None,
        map_definition: MapDefinition | None = None,
        team_id: str | None = None,
    ) -> Room:
        """Create a room and become its host."""
        payload: dict[str, Any] = {"name": name, "displayName": self.display_name}
        if configuration is not None:
            payload["configuration"] = configuration.to_dict()
        if map_definition is not None:
            payload["map"] = map_definition.to_dict()
        if team_id is not None:
            payload["teamId"] = team_id
        response = self._request("POST", "/api/v1/rooms", payload)
        return Room(self, response["roomId"], response)

    def join_room(self, join_code: str, *, team_id: str | None = None) -> Room:
        """Join a lobby; repeated joins by the same student are idempotent."""
        payload: dict[str, Any] = {"joinCode": join_code, "displayName": self.display_name}
        if team_id is not None:
            payload["teamId"] = team_id
        response = self._request("POST", "/api/v1/rooms/join", payload)
        return Room(self, response["roomId"], response)

    def _authenticate(self) -> None:
        response = self._request("POST", "/api/v1/auth/student", {"studentCode": self._student_code}, auth=False)
        self._access_token = str(response["accessToken"])
        self.student_id = str(response["studentId"])
        self._student_code = ""

    def _request(
        self,
        method: str,
        path: str,
        payload: Mapping[str, Any] | None = None,
        *,
        auth: bool = True,
    ) -> dict[str, Any]:
        if auth and self._access_token is None:
            self._authenticate()
        body = json.dumps(payload).encode("utf-8") if payload is not None else None
        headers = {"Accept": "application/json"}
        if body is not None:
            headers["Content-Type"] = "application/json"
        if auth and self._access_token is not None:
            headers["Authorization"] = f"Bearer {self._access_token}"
        request = urllib.request.Request(
            f"{self._base_url}{path}", data=body, headers=headers, method=method
        )
        try:
            with urllib.request.urlopen(request, timeout=self.timeout) as response:
                data = response.read()
        except urllib.error.HTTPError as error:
            try:
                payload_error = json.loads(error.read())
            except (json.JSONDecodeError, UnicodeDecodeError):
                payload_error = {}
            raise ClientError(
                error.code,
                str(payload_error.get("error", "http_error")),
                str(payload_error.get("message", f"Server returned HTTP {error.code}")),
            ) from error
        except (urllib.error.URLError, TimeoutError, OSError) as error:
            raise GameTransportError(f"Could not reach Remote Arena Game: {error}") from error
        try:
            return json.loads(data) if data else {}
        except (json.JSONDecodeError, UnicodeDecodeError) as error:
            raise GameTransportError("The server returned invalid JSON") from error


class Room:
    """Room facade for retrieving full public state and starting a match."""

    def __init__(self, client: GameClient, room_id: str, details: Mapping[str, Any]) -> None:
        self._client = client
        self.room_id = room_id
        self._details = dict(details)

    @property
    def join_code(self) -> str:
        """Shareable join code for the room."""
        return str(self._details["joinCode"])

    @property
    def practice_level(self) -> str | None:
        """Selected personal practice level from the last room response, if any."""
        return self._details.get("practiceLevel")

    @property
    def is_running(self) -> bool:
        """Whether the room currently has a running match."""
        return self.get_state().is_running

    def get_state(self) -> RoomState:
        """Return a consistent current snapshot; this read does not reset inactivity."""
        result = self._client._request("GET", f"/api/v1/rooms/{self.room_id}/state")
        self._details = dict(result["room"])
        return RoomState.from_dict(result["room"], result.get("state"), result.get("serverTimestamp"))

    def get_map(self) -> MapDefinition:
        """Return public map dimensions, obstacles, and spawn points."""
        result = self._client._request("GET", f"/api/v1/rooms/{self.room_id}/map")
        return MapDefinition.from_dict(result)

    def get_players(self) -> tuple[Player, ...]:
        """Return the agents in the latest snapshot."""
        return self.get_state().players

    def get_settings(self) -> MatchConfiguration:
        """Return current server-validated room settings."""
        return MatchConfiguration.from_dict(self._details["configuration"])

    def get_agent(self) -> Agent:
        """Return the action facade for this student's unique room agent."""
        if self._client.student_id is None:
            self._client._authenticate()
        return Agent(self._client, self)

    def set_ready(self, is_ready: bool = True) -> Room:
        """Set this player's readiness for the next match; return the updated room.

        When everyone is ready and the room has enough players, a three-second
        countdown begins. This call does not wait for the match to start.
        """
        self._details = self._client._request(
            "PUT", f"/api/v1/rooms/{self.room_id}/ready", {"isReady": is_ready}
        )
        return self

    def start_match(self) -> Room:
        """Mark the host ready; the match starts after all players are ready."""
        result = self._client._request("POST", f"/api/v1/rooms/{self.room_id}/start")
        self._details = result
        return self

    def stop_match(self) -> Room:
        """Stop a match you host or cancel a personal practice countdown."""
        result = self._client._request("POST", f"/api/v1/rooms/{self.room_id}/stop")
        self._details = result["room"]
        return self

    def retry_practice(self) -> Room:
        """End any current attempt and start a countdown on the selected level."""
        self._details = self._client._request("POST", f"/api/v1/rooms/{self.room_id}/retry")
        return self


class Agent:
    """Action facade for one authenticated student in a room."""

    def __init__(self, client: GameClient, room: Room) -> None:
        self._client = client
        self._room = room

    @property
    def is_alive(self) -> bool:
        """Read alive state from the latest public snapshot."""
        student_id = self._client.student_id
        return any(player.id == student_id and player.is_alive for player in self._room.get_state().players)

    @property
    def id(self) -> str:
        """Return the server-issued student/agent identifier."""
        if self._client.student_id is None:
            self._client._authenticate()
        return self._client.student_id or ""

    def move(self, direction: Direction) -> ActionResult:
        """Attempt one orthogonal grid move."""
        return self._action("move", {"direction": direction.value})

    def rotate(self, direction: Direction) -> ActionResult:
        """Change facing without moving the agent."""
        return self._action("rotate", {"direction": direction.value})

    def shoot(self) -> ActionResult:
        """Fire in the direction the agent is currently facing."""
        return self._action("shoot", {})

    def move_blocking(self, direction: Direction) -> ActionResult:
        """Move once; after acceptance wait for the movement cooldown in simulation time.

        Rejections return immediately. A RuntimeError means the action was accepted
        but the match or agent became unavailable before the wait could be confirmed.
        Avoid concurrent moves for the same student; later moves can still be rejected.
        """
        return self._blocking_action("move", {"direction": direction.value}, lambda settings: settings.movement_cooldown)

    def rotate_blocking(self, direction: Direction) -> ActionResult:
        """Rotate once and wait for its cooldown if accepted; see :meth:`move_blocking`."""
        return self._blocking_action("rotate", {"direction": direction.value}, lambda settings: settings.rotation_cooldown)

    def shoot_blocking(self) -> ActionResult:
        """Shoot once and wait for its cooldown if accepted; see :meth:`move_blocking`."""
        return self._blocking_action("shoot", {}, lambda settings: settings.shooting_cooldown)

    def _blocking_action(
        self, action: str, payload: dict[str, Any], cooldown: Callable[[MatchConfiguration], float]
    ) -> ActionResult:
        before = Room.get_state(self._room)
        result = self._action(action, payload)
        if not result.success:
            return result
        match_id = before.active_match_id
        if match_id is None:
            raise RuntimeError("Action was accepted, but its match could not be identified.")

        cooldown_seconds = cooldown(before.configuration)
        if not math.isfinite(cooldown_seconds) or cooldown_seconds < 0:
            raise RuntimeError("Action was accepted, but its cooldown is invalid.")
        state = Room.get_state(self._room)
        start_remaining = self._cooldown_remaining_time(state, match_id)
        while True:
            remaining = self._cooldown_remaining_time(state, match_id)
            # Avoid reporting readiness early because of float rounding.
            if cooldown_seconds == 0 or start_remaining - remaining >= cooldown_seconds + 1e-9:
                return result
            time.sleep(0.25)
            state = Room.get_state(self._room)

    def _cooldown_remaining_time(self, state: RoomState, match_id: str) -> float:
        if (state.active_match_id != match_id or not state.is_running or
                state.match_status != "Running" or state.remaining_time is None or
                not math.isfinite(state.remaining_time) or state.remaining_time < 0 or
                not any(player.id == self.id and player.is_alive for player in state.players)):
            raise RuntimeError("Action was accepted, but the match or agent became unavailable before its cooldown could be confirmed.")
        return state.remaining_time

    def _action(self, action: str, payload: dict[str, Any]) -> ActionResult:
        payload["commandId"] = secrets.token_hex(16)
        response = self._client._request(
            "POST", f"/api/v1/rooms/{self._room.room_id}/actions/{action}", payload
        )
        return ActionResult(bool(response["success"]), response.get("failureReason"))


class AsyncGameClient:
    """Async API-compatible facade. Blocking network calls run outside the event loop."""

    def __init__(
        self,
        server_url: str,
        student_code: str,
        display_name: str,
        *,
        timeout: float = 10.0,
    ) -> None:
        self._sync_client = GameClient(server_url, student_code, display_name, timeout=timeout)

    @property
    def student_id(self) -> str | None:
        """Authenticated server-issued student ID, if already available."""
        return self._sync_client.student_id

    async def create_room(self, name: str, **kwargs: Any) -> AsyncRoom:
        """Create a room without blocking the asyncio event loop."""
        room = await asyncio.to_thread(self._sync_client.create_room, name, **kwargs)
        return AsyncRoom(self._sync_client, room.room_id, room._details)

    async def join_room(self, join_code: str, *, team_id: str | None = None) -> AsyncRoom:
        """Join a room without blocking the asyncio event loop."""
        room = await asyncio.to_thread(self._sync_client.join_room, join_code, team_id=team_id)
        return AsyncRoom(self._sync_client, room.room_id, room._details)


class AsyncRoom(Room):
    """Async counterpart of :class:`Room`."""

    async def get_state(self) -> RoomState:
        """Retrieve the latest public snapshot without blocking the event loop."""
        return await asyncio.to_thread(super().get_state)

    async def get_is_running(self) -> bool:
        """Check room lifecycle without blocking the event loop."""
        state = await self.get_state()
        return state.is_running

    async def get_map(self) -> MapDefinition:
        """Retrieve the public map without blocking the event loop."""
        return await asyncio.to_thread(super().get_map)

    async def start_match(self) -> AsyncRoom:
        """Mark the host ready without blocking the event loop."""
        await asyncio.to_thread(super().start_match)
        return self

    async def stop_match(self) -> AsyncRoom:
        """Stop a hosted match or cancel a practice countdown."""
        await asyncio.to_thread(super().stop_match)
        return self

    async def retry_practice(self) -> AsyncRoom:
        """Restart practice with a fresh countdown."""
        await asyncio.to_thread(super().retry_practice)
        return self

    def get_agent(self) -> AsyncAgent:
        """Return the asynchronous agent facade."""
        return AsyncAgent(self._client, self)


class AsyncAgent(Agent):
    """Async counterpart of :class:`Agent`."""

    async def is_alive(self) -> bool:
        """Read alive state without blocking the event loop."""
        student_id = self._client.student_id
        players = await asyncio.to_thread(lambda: self._room.get_state().players)
        return any(player.id == student_id and player.is_alive for player in players)

    async def move(self, direction: Direction) -> ActionResult:
        """Submit one movement command asynchronously."""
        return await asyncio.to_thread(super().move, direction)

    async def rotate(self, direction: Direction) -> ActionResult:
        """Submit a facing change asynchronously."""
        return await asyncio.to_thread(super().rotate, direction)

    async def shoot(self) -> ActionResult:
        """Fire a projectile asynchronously."""
        return await asyncio.to_thread(super().shoot)

    async def move_blocking_async(self, direction: Direction) -> ActionResult:
        """Move and wait without blocking the event loop.

        Cancelling the await does not stop the worker thread or guarantee the
        action was not sent. See :meth:`Agent.move_blocking` for wait semantics.
        """
        return await asyncio.to_thread(super().move_blocking, direction)

    async def rotate_blocking_async(self, direction: Direction) -> ActionResult:
        """Rotate and wait without blocking the event loop; see :meth:`move_blocking_async`."""
        return await asyncio.to_thread(super().rotate_blocking, direction)

    async def shoot_blocking_async(self) -> ActionResult:
        """Shoot and wait without blocking the event loop; see :meth:`move_blocking_async`."""
        return await asyncio.to_thread(super().shoot_blocking)


def _position(value: Mapping[str, Any]) -> tuple[int, int]:
    return int(value["x"]), int(value["y"])


def _seconds(value: Any) -> float:
    """Parse System.TimeSpan text or numeric seconds."""
    if isinstance(value, (int, float)):
        seconds = float(value)
        if not math.isfinite(seconds):
            raise ValueError("Invalid duration")
        return seconds
    if not isinstance(value, str):
        raise ValueError("Invalid duration")
    day_count = 0
    remaining = value
    if "." in value and value.split(".", 1)[0].isdigit():
        day_text, remaining = value.split(".", 1)
        if ":" in remaining:
            day_count = int(day_text)
    pieces = remaining.split(":")
    if len(pieces) != 3:
        raise ValueError("Invalid duration")
    seconds = float(pieces[2])
    result = day_count * 86400 + int(pieces[0]) * 3600 + int(pieces[1]) * 60 + seconds
    if not math.isfinite(result):
        raise ValueError("Invalid duration")
    return result


def _duration(seconds: float) -> str:
    """Format seconds as a constant-culture TimeSpan string accepted by .NET."""
    whole_seconds = int(seconds)
    fraction = round((seconds - whole_seconds) * 10_000_000)
    hours, remainder = divmod(whole_seconds, 3600)
    minutes, seconds_part = divmod(remainder, 60)
    suffix = f".{fraction:07d}" if fraction else ""
    return f"{hours:02}:{minutes:02}:{seconds_part:02}{suffix}"
