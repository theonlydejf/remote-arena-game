/// <reference types="vite/client" />

import { useCallback, useEffect, useRef, useState } from "react";
import { HubConnectionBuilder, LogLevel } from "@microsoft/signalr";

type Point = { x: number; y: number };
type Player = {
  id: string;
  displayName: string;
  teamId?: string | null;
  position: Point;
  facing: "Up" | "Right" | "Down" | "Left";
  isAlive: boolean;
  eliminationReason?: string | null;
  shotsFired: number;
  hits: number;
};
type Projectile = {
  id: number;
  ownerPlayerId: string;
  position: { x: number; y: number };
  direction: "Up" | "Right" | "Down" | "Left";
  speed: number;
};
type Snapshot = {
  version: number;
  tick: number;
  status: string;
  gameMode: string;
  remainingTime: string;
  players: Player[];
  projectiles: Projectile[];
  outcome?: {
    winnerPlayerId?: string | null;
    winningTeamId?: string | null;
    reason: string;
    duration: string;
    eliminations: Array<{ order: number; playerId: string; displayName: string; reason: string }>;
  } | null;
};
type Room = {
  roomId: string;
  joinCode: string;
  name: string;
  hostStudentId: string;
  status: string;
  configuration: {
    gameMode: string;
    maximumPlayers: number;
    matchTimeLimit: string;
    movementCooldown: string;
    rotationCooldown: string;
    shootingCooldown: string;
    idleTimeout: string;
    projectileSpeed: number;
    friendlyFire: boolean;
  };
  players: Array<{ studentId: string; displayName: string; teamId?: string | null; isHost: boolean }>;
  activeMatchId?: string | null;
};
type RoomState = { room: Room; state: Snapshot | null };
type MapInfo = { width: number; height: number; obstacles: Point[]; spawnPoints: Point[] };
type Session = { token: string; studentId: string };
type UiError = { message: string; tone?: "warning" | "error" };

const API_URL = import.meta.env.VITE_ARENA_API_URL ?? (import.meta.env.DEV ? "http://localhost:8080" : "");
const playerColors = ["#f3b64b", "#75c9b8", "#a99cf4", "#e98773", "#72a7ef", "#d78bc9"];

function messageFrom(error: unknown): string {
  return error instanceof Error ? error.message : "Something went wrong. Please try again.";
}

async function api<T>(
  path: string,
  token: string,
  method = "GET",
  payload?: unknown,
): Promise<T> {
  const response = await fetch(`${API_URL}${path}`, {
    method,
    headers: {
      Authorization: `Bearer ${token}`,
      ...(payload ? { "Content-Type": "application/json" } : {}),
    },
    body: payload ? JSON.stringify(payload) : undefined,
  });
  const body = await response.json().catch(() => ({}));
  if (!response.ok) {
    throw new Error(body.message ?? `The server returned ${response.status}.`);
  }
  return body as T;
}

function directionVector(direction: Projectile["direction"]): Point {
  return {
    Up: { x: 0, y: -1 },
    Right: { x: 1, y: 0 },
    Down: { x: 0, y: 1 },
    Left: { x: -1, y: 0 },
  }[direction];
}

function ArenaCanvas({
  map,
  snapshot,
}: {
  map: MapInfo;
  snapshot: Snapshot | null;
}) {
  const canvasRef = useRef<HTMLCanvasElement>(null);
  const latestRef = useRef({
    map,
    snapshot,
    previousSnapshot: null as Snapshot | null,
    receivedAt: performance.now(),
  });
  if (latestRef.current.snapshot !== snapshot) {
    latestRef.current = {
      map,
      snapshot,
      previousSnapshot: latestRef.current.snapshot,
      receivedAt: performance.now(),
    };
  } else {
    latestRef.current.map = map;
  }

  useEffect(() => {
    const canvas = canvasRef.current;
    if (!canvas) return;
    const context = canvas.getContext("2d");
    if (!context) return;
    let frame = 0;
    const render = (time: number) => {
      const { map: currentMap, snapshot: currentState, previousSnapshot, receivedAt } = latestRef.current;
      const rect = canvas.getBoundingClientRect();
      const dpr = window.devicePixelRatio || 1;
      const width = Math.max(1, Math.floor(rect.width * dpr));
      const height = Math.max(1, Math.floor(rect.height * dpr));
      if (canvas.width !== width || canvas.height !== height) {
        canvas.width = width;
        canvas.height = height;
      }
      context.setTransform(dpr, 0, 0, dpr, 0, 0);
      const cell = Math.min(rect.width / currentMap.width, rect.height / currentMap.height);
      const left = (rect.width - cell * currentMap.width) / 2;
      const top = (rect.height - cell * currentMap.height) / 2;

      context.fillStyle = "#141917";
      context.fillRect(0, 0, rect.width, rect.height);
      context.fillStyle = "#1b211e";
      context.fillRect(left, top, cell * currentMap.width, cell * currentMap.height);

      context.strokeStyle = "rgba(204, 219, 205, .075)";
      context.lineWidth = 1;
      for (let x = 0; x <= currentMap.width; x++) {
        context.beginPath();
        context.moveTo(left + x * cell, top);
        context.lineTo(left + x * cell, top + currentMap.height * cell);
        context.stroke();
      }
      for (let y = 0; y <= currentMap.height; y++) {
        context.beginPath();
        context.moveTo(left, top + y * cell);
        context.lineTo(left + currentMap.width * cell, top + y * cell);
        context.stroke();
      }

      for (const obstacle of currentMap.obstacles) {
        context.fillStyle = "#46504a";
        context.fillRect(left + obstacle.x * cell + 2, top + obstacle.y * cell + 2, cell - 4, cell - 4);
        context.fillStyle = "rgba(255,255,255,.07)";
        context.fillRect(left + obstacle.x * cell + 4, top + obstacle.y * cell + 4, cell - 8, 3);
      }

      if (currentState) {
        const projectileAge = Math.min(.12, Math.max(0, (time - receivedAt) / 1000));
        for (const projectile of currentState.projectiles) {
          if (!projectile.position || !Number.isFinite(projectile.position.x) || !Number.isFinite(projectile.position.y))
            continue;
          const vector = directionVector(projectile.direction);
          const x = left + (projectile.position.x + vector.x * projectile.speed * projectileAge) * cell;
          const y = top + (projectile.position.y + vector.y * projectile.speed * projectileAge) * cell;
          context.beginPath();
          context.fillStyle = "#ffcf74";
          context.shadowColor = "#ffc861";
          context.shadowBlur = 12;
          context.arc(x, y, Math.max(3, cell * .11), 0, Math.PI * 2);
          context.fill();
          context.shadowBlur = 0;
        }

        currentState.players.forEach((player, index) => {
          if (!player.position || !Number.isFinite(player.position.x) || !Number.isFinite(player.position.y))
            return;
          const previousPlayer = previousSnapshot?.players.find((candidate) => candidate.id === player.id);
          const progress = Math.min(1, Math.max(0, (time - receivedAt) / 100));
          const previousPosition = previousPlayer?.position;
          const canInterpolate = previousPosition &&
            Number.isFinite(previousPosition.x) &&
            Number.isFinite(previousPosition.y);
          const gridX = canInterpolate
            ? previousPosition.x + (player.position.x - previousPosition.x) * progress
            : player.position.x;
          const gridY = canInterpolate
            ? previousPosition.y + (player.position.y - previousPosition.y) * progress
            : player.position.y;
          const x = left + (gridX + .5) * cell;
          const y = top + (gridY + .5) * cell;
          const color = playerColors[index % playerColors.length];
          context.globalAlpha = player.isAlive ? 1 : .35;
          context.fillStyle = color;
          context.beginPath();
          context.arc(x, y, cell * .3, 0, Math.PI * 2);
          context.fill();
          context.strokeStyle = "#101411";
          context.lineWidth = 2;
          context.stroke();

          const direction = directionVector(player.facing);
          context.beginPath();
          context.strokeStyle = "#17201b";
          context.lineWidth = Math.max(2, cell * .07);
          context.lineCap = "round";
          context.moveTo(x, y);
          context.lineTo(x + direction.x * cell * .28, y + direction.y * cell * .28);
          context.stroke();
          context.globalAlpha = 1;
        });
      }
      frame = requestAnimationFrame(render);
    };
    frame = requestAnimationFrame(render);
    return () => cancelAnimationFrame(frame);
  }, []);

  return <canvas aria-label="Live arena map" className="arena-canvas" ref={canvasRef} />;
}

function App() {
  const serverUrl = API_URL;
  const [studentCode, setStudentCode] = useState("");
  const [displayName, setDisplayName] = useState("");
  const [roomName, setRoomName] = useState("Friday Arena");
  const [joinCode, setJoinCode] = useState("");
  const [session, setSession] = useState<Session | null>(null);
  const [roomState, setRoomState] = useState<RoomState | null>(null);
  const [map, setMap] = useState<MapInfo | null>(null);
  const [error, setError] = useState<UiError | null>(null);
  const [busy, setBusy] = useState(false);
  const [live, setLive] = useState(false);
  const [tab, setTab] = useState<"board" | "results">("board");
  const [settingsDraft, setSettingsDraft] = useState<Room["configuration"] | null>(null);
  const [teamDraft, setTeamDraft] = useState<Record<string, string>>({});
  const [mapDraft, setMapDraft] = useState<MapInfo | null>(null);
  const [mapTool, setMapTool] = useState<"wall" | "spawn">("wall");
  const [leaderboard, setLeaderboard] = useState<Array<{ displayName: string; wins: number; hits: number }> | null>(null);

  const authenticatedRequest = useCallback(async () => {
    if (!session) throw new Error("Please sign in with your student code.");
    return session;
  }, [session]);

  const authenticate = useCallback(async (): Promise<Session> => {
    if (session) return session;
    if (!studentCode.trim() || !displayName.trim()) {
      throw new Error("Enter your teacher-issued access code and a display name to continue.");
    }
    const response = await fetch(`${serverUrl.replace(/\/$/, "")}/api/v1/auth/student`, {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ studentCode: studentCode.trim() }),
    });
    if (!response.ok) throw new Error("That student code did not work. Check it with your teacher.");
    const result = await response.json() as { accessToken: string; studentId: string };
    const nextSession = { token: result.accessToken, studentId: result.studentId };
    setSession(nextSession);
    setStudentCode("");
    return nextSession;
  }, [displayName, serverUrl, session, studentCode]);

  const openRoom = useCallback(async (room: Room, token: string) => {
    setRoomState({ room, state: null });
    setSettingsDraft(room.configuration);
    setTeamDraft(Object.fromEntries(room.players.map((member, index) => [
      member.studentId,
      member.teamId ?? (index % 2 === 0 ? "A" : "B"),
    ])));
    const details = await api<MapInfo>(`/api/v1/rooms/${room.roomId}/map`, token);
    setMap(details);
    setMapDraft(details);
    setTab("board");
    setError(null);
  }, []);

  useEffect(() => {
    const players = roomState?.room.players;
    if (!players) return;
    setTeamDraft((current) => {
      let updated: Record<string, string> | null = null;
      players.forEach((member, index) => {
        if (member.studentId in current) return;
        updated ??= { ...current };
        updated[member.studentId] = member.teamId ?? (index % 2 === 0 ? "A" : "B");
      });
      return updated ?? current;
    });
  }, [roomState?.room.players]);

  const runAction = useCallback(async (action: () => Promise<void>) => {
    setBusy(true);
    setError(null);
    try {
      await action();
    } catch (problem) {
      setError({ message: messageFrom(problem) });
    } finally {
      setBusy(false);
    }
  }, []);

  const createRoom = () => runAction(async () => {
    const currentSession = await authenticate();
    const room = await api<Room>("/api/v1/rooms", currentSession.token, "POST", {
      name: roomName,
      displayName,
    });
    await openRoom(room, currentSession.token);
  });

  const joinRoom = () => runAction(async () => {
    const currentSession = await authenticate();
    const room = await api<Room>("/api/v1/rooms/join", currentSession.token, "POST", {
      joinCode: joinCode.trim().toUpperCase(),
      displayName,
    });
    await openRoom(room, currentSession.token);
  });

  const refreshState = useCallback(async (roomId: string, token: string) => {
    const latest = await api<RoomState>(`/api/v1/rooms/${roomId}/state`, token);
    setRoomState(latest);
  }, []);

  useEffect(() => {
    if (!session || !roomState) return;
    let stopped = false;
    let connection: ReturnType<HubConnectionBuilder["build"]> | null = null;
    const roomId = roomState.room.roomId;

    void refreshState(roomId, session.token).catch((problem) => {
      if (!stopped) setError({ message: messageFrom(problem), tone: "warning" });
    });

    const timer = window.setInterval(() => {
      void refreshState(roomId, session.token).catch(() => undefined);
    }, 2500);

    connection = new HubConnectionBuilder()
      .withUrl(`${serverUrl.replace(/\/$/, "")}/hubs/arena`)
      .withAutomaticReconnect()
      .configureLogging(LogLevel.Error)
      .build();
    connection.on("RoomSnapshot", (snapshot: RoomState) => {
      if (stopped) return;
      setRoomState(snapshot);
      setLive(true);
    });
    connection.onreconnecting(() => {
      if (!stopped) setLive(false);
    });
    connection.onreconnected(() => {
      if (stopped) return;
      void connection?.invoke("JoinRoom", roomId)
        .then(() => { if (!stopped) setLive(true); })
        .catch(() => { if (!stopped) setLive(false); });
    });
    connection.onclose(() => {
      if (!stopped) setLive(false);
    });
    void connection.start()
      .then(() => connection?.invoke("JoinRoom", roomId))
      .catch(() => {
        if (!stopped) setLive(false);
      });

    return () => {
      stopped = true;
      window.clearInterval(timer);
      setLive(false);
      void connection?.stop();
    };
  }, [refreshState, roomState?.room.roomId, serverUrl, session]);

  useEffect(() => {
    if (!session || !roomState) return;
    let cancelled = false;
    void api<MapInfo>(`/api/v1/rooms/${roomState.room.roomId}/map`, session.token)
      .then((latestMap) => {
        if (cancelled) return;
        setMap(latestMap);
        if (roomState.room.status === "Running") setMapDraft(latestMap);
      })
      .catch(() => undefined);
    return () => { cancelled = true; };
  }, [roomState?.room.roomId, roomState?.room.status, roomState?.room.activeMatchId, session]);

  const startMatch = () => runAction(async () => {
    const currentSession = await authenticatedRequest();
    const room = await api<Room>(
      `/api/v1/rooms/${roomState!.room.roomId}/start`,
      currentSession.token,
      "POST",
    );
    setRoomState({ room, state: null });
  });

  const saveSettings = () => runAction(async () => {
    const currentSession = await authenticatedRequest();
    if (!settingsDraft || !mapDraft) throw new Error("Room settings are still loading.");
    const updated = await api<Room>(
      `/api/v1/rooms/${roomState!.room.roomId}/settings`,
      currentSession.token,
      "PUT",
      { configuration: settingsDraft, map: mapDraft },
    );
    setRoomState((current) => current ? { ...current, room: updated } : current);
    setSettingsDraft(updated.configuration);
    setMap(mapDraft);
  });

  const toggleMapCell = (x: number, y: number) => {
    const position = { x, y };
    const key = `${x},${y}`;
    setMapDraft((current) => {
      if (!current) return current;
      const obstacles = current.obstacles.filter((cell) => `${cell.x},${cell.y}` !== key);
      const spawnPoints = current.spawnPoints.filter((cell) => `${cell.x},${cell.y}` !== key);
      if (mapTool === "wall") {
        if (obstacles.length === current.obstacles.length && !current.spawnPoints.some((cell) => `${cell.x},${cell.y}` === key))
          obstacles.push(position);
        return { ...current, obstacles };
      }
      if (current.spawnPoints.some((cell) => `${cell.x},${cell.y}` === key)) {
        const minimumSpawns = settingsDraft?.maximumPlayers ?? roomState?.room.configuration.maximumPlayers ?? 2;
        return current.spawnPoints.length <= minimumSpawns
          ? current
          : { ...current, spawnPoints };
      }
      if (current.obstacles.some((cell) => `${cell.x},${cell.y}` === key))
        return current;
      return { ...current, spawnPoints: [...current.spawnPoints, position] };
    });
  };

  const assignTeams = () => runAction(async () => {
    const currentSession = await authenticatedRequest();
    const updated = await api<Room>(
      `/api/v1/rooms/${roomState!.room.roomId}/teams`,
      currentSession.token,
      "PUT",
      { teams: teamDraft },
    );
    setRoomState((current) => current ? { ...current, room: updated } : current);
  });

  const leaveRoom = () => {
    setRoomState(null);
    setMap(null);
    setError(null);
    setLive(false);
  };

  const loadLeaderboard = () => runAction(async () => {
    const currentSession = await authenticate();
    const rows = await api<Array<{ displayName: string; wins: number; hits: number }>>(
      "/api/v1/leaderboard",
      currentSession.token,
    );
    setLeaderboard(rows);
  });

  if (roomState && map) {
    const room = roomState.room;
    const snapshot = roomState.state;
    const host = session?.studentId === room.hostStudentId;
    const winner = snapshot?.outcome?.winnerPlayerId
      ? snapshot.players.find((player) => player.id === snapshot.outcome?.winnerPlayerId)
      : null;

    return (
      <main className="app-shell game-shell">
        <header className="topbar">
          <a className="brand" href="#" onClick={(event) => { event.preventDefault(); leaveRoom(); }}>
            <span className="brand-mark">RA</span><span>Remote Arena</span>
          </a>
          <div className="topbar-right">
            <span className={`connection ${live ? "is-live" : ""}`}><i />{live ? "LIVE" : "RECONNECTING"}</span>
            <button className="button button-quiet" onClick={leaveRoom}>Leave room</button>
          </div>
        </header>

        <section className="match-heading">
          <div>
            <p className="eyebrow">CLASSROOM ARENA <span>·</span> {room.configuration.gameMode === "Teams" ? "TEAM MATCH" : "FREE FOR ALL"}</p>
            <h1>{room.name}</h1>
            <p className="muted">Room code <strong className="code-chip">{room.joinCode}</strong> <span className="inline-dot">·</span> {room.players.length} fighters</p>
          </div>
          <div className="match-timer">
            <span className="timer-label">{snapshot?.status === "Finished" ? "MATCH COMPLETE" : "TIME REMAINING"}</span>
            <strong>{snapshot ? formatTime(snapshot.remainingTime) : "—:—"}</strong>
          </div>
        </section>

        {error && <div className={`notice ${error.tone ?? ""}`} role="alert">{error.message}</div>}

        {snapshot?.status === "Finished" && snapshot.outcome && (
          <section className="result-banner">
            <span className="result-icon">✦</span>
            <div>
              <span className="eyebrow">FINAL RESULT · {humanize(snapshot.outcome.reason)}</span>
              <h2>{snapshot.outcome.winningTeamId ? `Team ${snapshot.outcome.winningTeamId} wins` : winner ? `${winner.displayName} wins` : "Match finished"}</h2>
            </div>
            <button className="button button-secondary" onClick={startMatch} disabled={!host || busy}>Play again</button>
          </section>
        )}

        <section className="game-layout">
          <div className="arena-panel">
            <div className="panel-heading">
              <div><span className="panel-kicker">LIVE FIELD</span><h2>The arena</h2></div>
              <span className="tick-badge">TICK {snapshot?.tick ?? "—"}</span>
            </div>
            <ArenaCanvas map={map} snapshot={snapshot} />
            <div className="arena-legend"><span><i className="legend-agent" />Agent</span><span><i className="legend-projectile" />Projectile</span><span><i className="legend-wall" />Obstacle</span></div>
          </div>

          <aside className="side-column">
            <section className="side-card roster-card">
              <div className="panel-heading compact"><div><span className="panel-kicker">THE LINEUP</span><h2>Players <span className="count-pill">{snapshot?.players.filter((player) => player.isAlive).length ?? room.players.length}</span></h2></div></div>
              <div className="roster-list">
                {(snapshot?.players.length ? snapshot.players : room.players.map((member, index) => ({
                  id: member.studentId,
                  displayName: member.displayName,
                  teamId: member.teamId,
                  isAlive: true,
                  position: { x: 0, y: 0 },
                  facing: "Up" as const,
                  shotsFired: 0,
                  hits: 0,
                }))).map((player, index) => (
                  <div className={`roster-row ${player.isAlive ? "" : "is-eliminated"}`} key={player.id}>
                    <span className="player-avatar" style={{ "--player-color": playerColors[index % playerColors.length] } as React.CSSProperties}>{player.displayName.slice(0, 1).toUpperCase()}</span>
                    <span className="player-details"><strong>{player.displayName}</strong><small>{player.teamId ? `TEAM ${player.teamId}` : player.isAlive ? "IN THE ARENA" : "ELIMINATED"}</small></span>
                    <span className={`status-tag ${player.isAlive ? "alive" : "dead"}`}>{player.isAlive ? "ALIVE" : "OUT"}</span>
                  </div>
                ))}
                {!room.players.length && <p className="empty-copy">Waiting for players to join.</p>}
              </div>
              {room.status !== "Running" && host && (
                <>
                  <section className="lobby-settings">
                    <span className="panel-kicker">ROOM SETTINGS</span>
                              <label>GAME MODE
                      <select value={settingsDraft?.gameMode ?? room.configuration.gameMode} onChange={(event) => setSettingsDraft((current) => current ? { ...current, gameMode: event.target.value } : current)}>
                        <option value="FreeForAll">Free for all</option><option value="Teams">Teams</option>
                      </select>
                    </label>
                    <div className="setting-pair">
                      <label>PLAYER LIMIT<input type="number" min={2} max={16} value={settingsDraft?.maximumPlayers ?? room.configuration.maximumPlayers} onChange={(event) => setSettingsDraft((current) => current ? { ...current, maximumPlayers: Number(event.target.value) } : current)} /></label>
                      <label>MATCH SECONDS<input type="number" min={10} max={7200} value={durationSeconds(settingsDraft?.matchTimeLimit ?? room.configuration.matchTimeLimit)} onChange={(event) => setSettingsDraft((current) => current ? { ...current, matchTimeLimit: formatDuration(Number(event.target.value)) } : current)} /></label>
                    </div>
                    <div className="setting-pair">
                      <label>MOVE COOLDOWN · MS<input type="number" min={0} max={10000} step={25} value={durationMilliseconds(settingsDraft?.movementCooldown ?? room.configuration.movementCooldown)} onChange={(event) => setSettingsDraft((current) => current ? { ...current, movementCooldown: formatDuration(Number(event.target.value) / 1000) } : current)} /></label>
                      <label>ROTATE COOLDOWN · MS<input type="number" min={0} max={10000} step={25} value={durationMilliseconds(settingsDraft?.rotationCooldown ?? room.configuration.rotationCooldown)} onChange={(event) => setSettingsDraft((current) => current ? { ...current, rotationCooldown: formatDuration(Number(event.target.value) / 1000) } : current)} /></label>
                    </div>
                    <div className="setting-pair">
                      <label>SHOOT COOLDOWN · MS<input type="number" min={0} max={10000} step={25} value={durationMilliseconds(settingsDraft?.shootingCooldown ?? room.configuration.shootingCooldown)} onChange={(event) => setSettingsDraft((current) => current ? { ...current, shootingCooldown: formatDuration(Number(event.target.value) / 1000) } : current)} /></label>
                      <label>IDLE TIMEOUT · SEC<input type="number" min={1} max={600} value={durationSeconds(settingsDraft?.idleTimeout ?? room.configuration.idleTimeout)} onChange={(event) => setSettingsDraft((current) => current ? { ...current, idleTimeout: formatDuration(Number(event.target.value)) } : current)} /></label>
                    </div>
                    <div className="setting-pair">
                      <label>PROJECTILE SPEED<input type="number" min={0.1} max={100} step={0.5} value={settingsDraft?.projectileSpeed ?? room.configuration.projectileSpeed} onChange={(event) => setSettingsDraft((current) => current ? { ...current, projectileSpeed: Number(event.target.value) } : current)} /></label>
                      <label className="check-setting"><input type="checkbox" checked={settingsDraft?.friendlyFire ?? room.configuration.friendlyFire} onChange={(event) => setSettingsDraft((current) => current ? { ...current, friendlyFire: event.target.checked } : current)} /> ALLOW FRIENDLY FIRE</label>
                    </div>
                    <button className="button button-quiet full-button" onClick={saveSettings} disabled={busy || !settingsDraft || !mapDraft || mapDraft.spawnPoints.length < settingsDraft.maximumPlayers}>Save settings</button>
                  </section>
                  {mapDraft && (
                    <section className="lobby-settings map-settings">
                      <span className="panel-kicker">ARENA MAP</span>
                      <div className="map-tools">
                        <button className={mapTool === "wall" ? "selected" : ""} onClick={() => setMapTool("wall")} aria-pressed={mapTool === "wall"}>Walls</button>
                        <button className={mapTool === "spawn" ? "selected" : ""} onClick={() => setMapTool("spawn")} aria-pressed={mapTool === "spawn"}>Spawn points</button>
                      </div>
                      <div className="map-editor" style={{ gridTemplateColumns: `repeat(${mapDraft.width}, minmax(0, 1fr))` }}>
                        {Array.from({ length: mapDraft.width * mapDraft.height }, (_, index) => {
                          const x = index % mapDraft.width;
                          const y = Math.floor(index / mapDraft.width);
                          const obstacle = mapDraft.obstacles.some((cell) => cell.x === x && cell.y === y);
                          const spawn = mapDraft.spawnPoints.some((cell) => cell.x === x && cell.y === y);
                          const cellName = obstacle ? "wall" : spawn ? "spawn point" : "empty";
                          return (
                            <button
                              className={`map-cell ${obstacle ? "wall" : ""} ${spawn ? "spawn" : ""}`}
                              key={`${x},${y}`}
                              aria-label={`Cell ${x}, ${y}: ${cellName}`}
                              onClick={() => toggleMapCell(x, y)}
                            />
                          );
                        })}
                      </div>
                      <span className="map-counts">{mapDraft.obstacles.length} walls · {mapDraft.spawnPoints.length}/{settingsDraft?.maximumPlayers ?? room.configuration.maximumPlayers} spawns</span>
                    </section>
                  )}
                  {settingsDraft?.gameMode === "Teams" && room.players.length >= 2 && (
                    <section className="lobby-settings teams-settings">
                      <span className="panel-kicker">TEAM ASSIGNMENTS</span>
                      {room.players.map((member, index) => (
                        <label key={member.studentId}>{member.displayName}
                          <select value={teamDraft[member.studentId] ?? (index % 2 === 0 ? "A" : "B")} onChange={(event) => setTeamDraft((current) => ({ ...current, [member.studentId]: event.target.value }))}>
                            <option value="A">Team A</option><option value="B">Team B</option>
                          </select>
                        </label>
                      ))}
                      <button className="button button-quiet full-button" onClick={assignTeams} disabled={busy}>Save teams</button>
                    </section>
                  )}
                  <button className="button button-primary full-button" onClick={startMatch} disabled={busy || room.players.length < 2}>
                    {busy ? "Working…" : room.players.length < 2 ? "Waiting for a second player" : "Start match"}
                  </button>
                </>
              )}
              {!roomState.state && !host && <p className="host-note">The room host will start the match when everyone is ready.</p>}
            </section>

            <section className="side-card stats-card">
              <div className="panel-heading compact"><div><span className="panel-kicker">MATCH ACTIVITY</span><h2>At a glance</h2></div></div>
              <div className="stat-grid">
                <div><strong>{snapshot?.players.filter((player) => player.isAlive).length ?? room.players.length}</strong><span>ALIVE</span></div>
                <div><strong>{snapshot?.projectiles.length ?? 0}</strong><span>PROJECTILES</span></div>
                <div><strong>{snapshot?.players.reduce((total, player) => total + player.hits, 0) ?? 0}</strong><span>HITS</span></div>
              </div>
            </section>
          </aside>
        </section>

        {snapshot?.status === "Finished" && snapshot.outcome && (
          <section className="results-panel">
            <div className="results-tabs">
              <button className={tab === "board" ? "active" : ""} onClick={() => setTab("board")}>Match summary</button>
              <button className={tab === "results" ? "active" : ""} onClick={() => setTab("results")}>Elimination order</button>
            </div>
            {tab === "board" ? (
              <div className="results-grid">
                {snapshot.players.map((player) => (
                  <div className="result-player" key={player.id}>
                    <span>{player.displayName}</span><strong>{player.hits} <small>HITS</small></strong><strong>{player.shotsFired} <small>SHOTS</small></strong>
                  </div>
                ))}
              </div>
            ) : (
              <ol className="elimination-list">
                {snapshot.outcome.eliminations.map((event) => (
                  <li key={`${event.order}-${event.playerId}`}><span className="order-number">{String(event.order).padStart(2, "0")}</span><strong>{event.displayName}</strong><span>{humanize(event.reason)}</span></li>
                ))}
                {!snapshot.outcome.eliminations.length && <p className="empty-copy">No eliminations this round.</p>}
              </ol>
            )}
          </section>
        )}
      </main>
    );
  }

  return (
    <main className="app-shell home-shell">
      <header className="topbar">
        <a className="brand" href="#"><span className="brand-mark">RA</span><span>Remote Arena</span></a>
        <div className="topbar-right"><span className="topbar-caption">A game for curious minds</span></div>
      </header>
      <section className="hero-section">
        <div className="hero-copy">
          <p className="eyebrow"><span className="status-pulse" /> MULTIPLAYER PROGRAMMING ARENA</p>
          <h1>Think fast.<br /><em>Code smart.</em></h1>
          <p className="hero-description">Build an autonomous agent, read the arena, and out-think your classmates. Your code is the controller.</p>
          <div className="learning-points"><span>01 <b>Write a bot</b></span><span>02 <b>Join your room</b></span><span>03 <b>Play to win</b></span></div>
        </div>
        <div className="hero-graphic" aria-hidden="true">
          <div className="graphic-orbit orbit-one" /><div className="graphic-orbit orbit-two" />
          <span className="graphic-wall wall-one" /><span className="graphic-wall wall-two" />
          <span className="graphic-agent agent-one">A</span><span className="graphic-agent agent-two">B</span>
          <span className="graphic-shot shot-one" /><span className="graphic-shot shot-two" />
          <span className="graphic-crosshair">+</span>
          <span className="graphic-coord coord-a">04, 02</span><span className="graphic-coord coord-b">08, 06</span>
        </div>
      </section>

      {error && <div className="notice" role="alert">{error.message}</div>}

      {!session ? (
        <section className="access-panel">
          <div className="access-intro"><span className="panel-kicker">PLAYER ACCESS</span><h2>Ready when you are.</h2><p>Your teacher has your personal access code. No account or email needed.</p></div>
          <div className="access-fields">
            <label>STUDENT ACCESS CODE<input autoComplete="off" autoCapitalize="characters" value={studentCode} onChange={(event) => setStudentCode(event.target.value)} placeholder="RAG-7K4M-P9Q2-3X8N" /></label>
            <label>DISPLAY NAME<input autoComplete="nickname" value={displayName} onChange={(event) => setDisplayName(event.target.value)} placeholder="What should we call you?" maxLength={32} /></label>
          </div>
          <div className="access-footer"><span>Your access code is only used to sign in and is never saved in your browser.</span>          <button className="button button-primary" disabled={busy} onClick={() => runAction(async () => { await authenticate(); })}>{busy ? "Working…" : "Continue"} <span>↗</span></button></div>
        </section>
      ) : (
        <section className="welcome-panel">
          <div><span className="panel-kicker">SIGNED IN AS</span><h2>{displayName}</h2><p>Your code is held in memory only for this session.</p></div>
          <button className="button button-quiet" onClick={() => { setSession(null); setDisplayName(""); setError(null); }}>Sign out</button>
        </section>
      )}

      <section className="room-actions">
        <div className="action-card create-card">
          <div className="action-icon">＋</div><span className="panel-kicker">HOST A GAME</span><h2>Start a new room</h2><p>Set up an arena and invite your classmates with a room code.</p>
          <label>ROOM NAME<input value={roomName} onChange={(event) => setRoomName(event.target.value)} maxLength={80} /></label>
          <button className="button button-primary full-button" disabled={busy || !session} onClick={createRoom}>{busy ? "Working…" : "Create room"} <span>↗</span></button>
        </div>
        <div className="action-card join-card">
          <div className="action-icon join-icon">⌁</div><span className="panel-kicker">JOIN YOUR CLASS</span><h2>Enter a room code</h2><p>Got a code from your host? Jump straight into the lobby.</p>
          <label>ROOM CODE<input value={joinCode} onChange={(event) => setJoinCode(event.target.value.toUpperCase())} placeholder="ABCD12" maxLength={12} /></label>
          <button className="button button-secondary full-button" disabled={busy || !session || !joinCode.trim()} onClick={joinRoom}>{busy ? "Working…" : "Join room"} <span>↗</span></button>
        </div>
      </section>

      <section className="leaderboard-section">
        <div><span className="panel-kicker">THE CLASSROOM</span><h2>Leaderboard</h2><p>A little friendly competition goes a long way.</p></div>
        <button className="button button-quiet" onClick={loadLeaderboard} disabled={busy}>View standings <span>↗</span></button>
        {leaderboard && <div className="leaderboard-list">{leaderboard.slice(0, 8).map((player, index) => <div key={`${player.displayName}-${index}`}><span className="rank">{String(index + 1).padStart(2, "0")}</span><strong>{player.displayName}</strong><span>{player.wins} wins</span><span>{player.hits} hits</span></div>)}</div>}
      </section>

      <footer className="site-footer"><span>REMOTE ARENA GAME</span><span>Learn by building. Win by thinking.</span><label>SERVER <input aria-label="Arena server URL" value={serverUrl} readOnly /></label></footer>
    </main>
  );
}

function formatTime(value: string): string {
  const parts = value.split(":");
  if (parts.length !== 3) return value;
  const totalSeconds = Math.ceil(Number(parts[0]) * 3600 + Number(parts[1]) * 60 + Number(parts[2]));
  return `${String(Math.floor(totalSeconds / 60)).padStart(2, "0")}:${String(totalSeconds % 60).padStart(2, "0")}`;
}

function humanize(value: string): string {
  return value.replace(/([a-z])([A-Z])/g, "$1 $2");
}

function durationSeconds(value: string): number {
  const parts = value.split(":");
  if (parts.length !== 3) return 0;
  return Number(parts[0]) * 3600 + Number(parts[1]) * 60 + Number.parseFloat(parts[2]);
}

function durationMilliseconds(value: string): number {
  return Math.round(durationSeconds(value) * 1000);
}

function formatDuration(seconds: number): string {
  const totalMilliseconds = Math.max(0, Math.round(seconds * 1000));
  const total = Math.floor(totalMilliseconds / 1000);
  const hours = String(Math.floor(total / 3600)).padStart(2, "0");
  const minutes = String(Math.floor((total % 3600) / 60)).padStart(2, "0");
  const remainder = String(total % 60).padStart(2, "0");
  const milliseconds = totalMilliseconds % 1000;
  return `${hours}:${minutes}:${remainder}${milliseconds ? `.${String(milliseconds).padStart(3, "0")}` : ""}`;
}

export default App;
