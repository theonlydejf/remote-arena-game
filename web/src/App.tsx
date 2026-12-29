/// <reference types="vite/client" />

import { useCallback, useEffect, useMemo, useRef, useState } from "react";
import { HubConnectionBuilder, LogLevel } from "@microsoft/signalr";

import { api, API_URL, type Point, type Projectile, type Player, type Room, type RoomState,
  type Snapshot, type MapInfo, type Session, type UiError, type PracticeLevel } from "./api";
import { PracticeRoom } from "./PracticeRoom";

const playerColors = ["#f3b64b", "#75c9b8", "#a99cf4", "#e98773", "#72a7ef", "#d78bc9"];

function messageFrom(error: unknown): string {
  return error instanceof Error ? error.message : "Something went wrong. Please try again.";
}

function roomSettingsDraft(configuration: Room["configuration"]): Room["configuration"] {
  return configuration.maximumPlayers === 1 ? { ...configuration, gameMode: "SoloPractice" } : configuration;
}

function directionVector(direction: Projectile["direction"]): Point {
  return {
    Up: { x: 0, y: -1 },
    Right: { x: 1, y: 0 },
    Down: { x: 0, y: 1 },
    Left: { x: -1, y: 0 },
  }[direction];
}

function playerMarkers(players: Player[]) {
  return players.flatMap((player, index) => {
    if (!player.position || !Number.isFinite(player.position.x) || !Number.isFinite(player.position.y))
      return [];

    // Center each row within the tile, keeping the roster's order and colors.
    const { x, y } = player.position;
    const occupants = players.filter((other) => other.position?.x === x && other.position.y === y);
    const slot = occupants.indexOf(player);
    const columns = Math.ceil(Math.sqrt(occupants.length));
    const rows = Math.ceil(occupants.length / columns);
    const row = Math.floor(slot / columns);
    const rowSize = Math.min(columns, occupants.length - row * columns);
    return [{
      player,
      color: playerColors[index % playerColors.length],
      x: x + .5 + (slot % columns - (rowSize - 1) / 2) / columns,
      y: y + .5 + (row - (rows - 1) / 2) / columns,
      scale: 1 / columns,
    }];
  });
}

function ArenaCanvas({
  map,
  snapshot,
  coordinates = false,
}: {
  map: MapInfo;
  snapshot: Snapshot | null;
  coordinates?: boolean;
}) {
  const canvasRef = useRef<HTMLCanvasElement>(null);
  const markers = useMemo(() => playerMarkers(snapshot?.players ?? []), [snapshot]);
  const latestRef = useRef({
    map,
    snapshot,
    markers,
    previousMarkers: markers,
    receivedAt: performance.now(),
  });
  if (latestRef.current.snapshot !== snapshot) {
    latestRef.current = {
      map,
      snapshot,
      markers,
      previousMarkers: latestRef.current.markers,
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
      const { map: currentMap, snapshot: currentState, markers, previousMarkers, receivedAt } = latestRef.current;
      const rect = canvas.getBoundingClientRect();
      const dpr = window.devicePixelRatio || 1;
      const width = Math.max(1, Math.floor(rect.width * dpr));
      const height = Math.max(1, Math.floor(rect.height * dpr));
      if (canvas.width !== width || canvas.height !== height) {
        canvas.width = width;
        canvas.height = height;
      }
      context.setTransform(dpr, 0, 0, dpr, 0, 0);
      const padding = coordinates ? 36 : 0;
      const cell = Math.max(0, Math.min((rect.width - padding) / currentMap.width, (rect.height - padding) / currentMap.height));
      const left = (rect.width - cell * currentMap.width) / 2;
      const top = (rect.height - cell * currentMap.height) / 2;

      context.fillStyle = "#141917";
      context.fillRect(0, 0, rect.width, rect.height);
      context.fillStyle = "#1b211e";
      context.fillRect(left, top, cell * currentMap.width, cell * currentMap.height);

      if (coordinates) {
        context.fillStyle = "#97a399";
        context.font = "11px monospace";
        context.textAlign = "center";
        context.textBaseline = "middle";
        for (let x = 0; x < currentMap.width; x++)
          context.fillText(String(x), left + (x + .5) * cell, top - 10);
        for (let y = 0; y < currentMap.height; y++)
          context.fillText(String(y), left - 11, top + (y + .5) * cell);
      }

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

        const progress = Math.min(1, Math.max(0, (time - receivedAt) / 100));
        for (const marker of markers) {
          const { player, color } = marker;
          const previous = previousMarkers.find((m) => m.player.id === player.id) ?? marker;
          const x = left + (previous.x + (marker.x - previous.x) * progress) * cell;
          const y = top + (previous.y + (marker.y - previous.y) * progress) * cell;
          const scale = previous.scale + (marker.scale - previous.scale) * progress;
          const size = cell * scale;
          context.globalAlpha = player.isAlive ? 1 : .35;
          context.fillStyle = color;
          context.beginPath();
          context.arc(x, y, size * .3, 0, Math.PI * 2);
          context.fill();
          context.strokeStyle = "#101411";
          context.lineWidth = 2 * scale;
          context.stroke();

          const direction = directionVector(player.facing);
          context.beginPath();
          context.strokeStyle = "#17201b";
          context.lineWidth = Math.max(2 * scale, size * .07);
          context.lineCap = "round";
          context.moveTo(x, y);
          context.lineTo(x + direction.x * size * .28, y + direction.y * size * .28);
          context.stroke();
          context.globalAlpha = 1;
        }
      }
      frame = requestAnimationFrame(render);
    };
    frame = requestAnimationFrame(render);
    return () => cancelAnimationFrame(frame);
  }, [coordinates]);

  return <canvas aria-label="Live arena map" className="arena-canvas" ref={canvasRef} />;
}

function App() {
  const serverUrl = API_URL;
  const [watchId, setWatchId] = useState(() => new URLSearchParams(location.hash.slice(1)).get("watch"));
  const [studentCode, setStudentCode] = useState("");
  const [displayName, setDisplayName] = useState("");
  const [roomName, setRoomName] = useState("Friday Arena");
  const [joinAsPlayer, setJoinAsPlayer] = useState(true);
  const [joinCode, setJoinCode] = useState("");
  const [joinTeam, setJoinTeam] = useState("");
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

  // Pasting a watch link into an existing arena tab can change only the URL fragment.
  useEffect(() => {
    const changeViewer = () => {
      const next = new URLSearchParams(location.hash.slice(1)).get("watch");
      if (next === watchId) return;
      setRoomState(null);
      setMap(null);
      setError(null);
      setWatchId(next);
    };
    window.addEventListener("hashchange", changeViewer);
    return () => window.removeEventListener("hashchange", changeViewer);
  }, [watchId]);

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
    setSettingsDraft(roomSettingsDraft(room.configuration));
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
      joinAsPlayer,
      displayName: joinAsPlayer ? displayName : undefined,
    });
    await openRoom(room, currentSession.token);
  });

  const openPractice = () => runAction(async () => {
    const { token } = await authenticatedRequest();
    const room = await api<Room>("/api/v1/practice", token, "POST", { displayName });
    await openRoom(room, token);
  });

  useEffect(() => {
    if (!watchId) return;
    let active = true;
    const path = `/api/v1/rooms/${encodeURIComponent(watchId)}`;
    void Promise.all([api<RoomState>(path + "/state", ""), api<MapInfo>(path + "/map", "")])
      .then(([state, details]) => {
        if (!active) return;
        if (!state.room.practiceLevel) throw new Error("This link does not point to a practice room.");
        setRoomState(state);
        setMap(details);
      })
      .catch(() => {
        if (active) setError({ message: "This watch link is unavailable. Check the link with the student." });
      });
    return () => { active = false; };
  }, [watchId]);

  const joinRoom = (code: string, teamId?: string) => runAction(async () => {
    const currentSession = await authenticate();
    const room = await api<Room>("/api/v1/rooms/join", currentSession.token, "POST", {
      joinCode: code.trim().toUpperCase(),
      displayName,
      teamId: teamId?.trim() || undefined,
    });
    if (roomState?.room.roomId === room.roomId) {
      setRoomState((current) => current?.room.roomId === room.roomId ? { ...current, room } : current);
    } else {
      await openRoom(room, currentSession.token);
    }
  });

  const applySnapshot = useCallback((latest: RoomState) => {
    setRoomState((current) => {
      if (current?.room.roomId !== latest.room.roomId) return current;
      if (!latest.room.practiceLevel) return latest;
      if (current.serverTimestamp && latest.serverTimestamp &&
          Date.parse(current.serverTimestamp) > Date.parse(latest.serverTimestamp)) return current;
      // Public broadcasts omit the owner's personal SDK code.
      return { ...latest, room: { ...latest.room, joinCode: current.room.joinCode } };
    });
  }, []);

  useEffect(() => {
    if ((!session && !watchId) || !roomState) return;
    let stopped = false;
    const roomId = roomState.room.roomId;
    const refresh = async () => {
      const latest = await api<RoomState>(`/api/v1/rooms/${roomId}/state`, watchId ? "" : session?.token ?? "");
      if (!stopped) applySnapshot(latest);
    };
    void refresh().catch((problem) => {
      if (!stopped) setError({ message: messageFrom(problem), tone: "warning" });
    });

    const timer = window.setInterval(() => {
      void refresh().catch(() => undefined);
    }, 2500);

    const connection = new HubConnectionBuilder()
      .withUrl(`${serverUrl.replace(/\/$/, "")}/hubs/arena`)
      .withAutomaticReconnect()
      .configureLogging(LogLevel.Error)
      .build();
    connection.on("RoomSnapshot", (snapshot: RoomState) => {
      if (stopped) return;
      applySnapshot(snapshot);
      setLive(true);
    });
    connection.onreconnecting(() => { if (!stopped) setLive(false); });
    connection.onclose(() => { if (!stopped) setLive(false); });
    connection.onreconnected(() => connection.invoke("JoinRoom", roomId));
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
  }, [applySnapshot, roomState?.room.roomId, serverUrl, session, watchId]);

  const practiceAction = (action: "start" | "retry" | PracticeLevel) => runAction(async () => {
    const { token } = await authenticatedRequest();
    const path = `/api/v1/rooms/${roomState!.room.roomId}`;
    if (action === "start" || action === "retry") {
      await api<Room>(path + "/" + action, token, "POST");
      applySnapshot(await api<RoomState>(path + "/state", token));
    } else {
      applySnapshot(await api<RoomState>(path + "/practice", token, "PUT", { level: action }));
    }
  });

  const setReady = (isReady: boolean) => runAction(async () => {
    const currentSession = await authenticatedRequest();
    const room = await api<Room>(
      `/api/v1/rooms/${roomState!.room.roomId}/ready`,
      currentSession.token,
      "PUT",
      { isReady },
    );
    setRoomState((current) => current ? { ...current, room } : current);
  });

  const stopMatch = () => runAction(async () => {
    const currentSession = await authenticatedRequest();
    const roomId = roomState!.room.roomId;
    const result = await api<RoomState>(`/api/v1/rooms/${roomId}/stop`, currentSession.token, "POST");
    setRoomState((current) => current?.room.roomId === roomId ? result : current);
  });

  const saveSettings = () => runAction(async () => {
    const currentSession = await authenticatedRequest();
    if (!settingsDraft || !mapDraft) throw new Error("Room settings are still loading.");
    const configuration = settingsDraft.gameMode === "SoloPractice"
      ? { ...settingsDraft, gameMode: "FreeForAll" }
      : settingsDraft;
    const updated = await api<Room>(
      `/api/v1/rooms/${roomState!.room.roomId}/settings`,
      currentSession.token,
      "PUT",
      { configuration, map: mapDraft },
    );
    setRoomState((current) => current ? { ...current, room: updated } : current);
    setSettingsDraft(roomSettingsDraft(updated.configuration));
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
    if (watchId) {
      history.replaceState(null, "", location.pathname);
      setWatchId(null);
    }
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

  if (watchId && (!roomState || !map)) {
    return <main className="app-shell game-shell">
      <p className="notice" role="status">{error?.message ?? "Opening the live arena…"}</p>
      <button className="button button-quiet" onClick={leaveRoom}>Back to home</button>
    </main>;
  }

  if (roomState && map) {
    const room = roomState.room;
    const snapshot = roomState.state;
    const host = session?.studentId === room.hostStudentId;
    const self = room.players.find((player) => player.studentId === session?.studentId);
    const lobby = room.status !== "Running";
    const soloPractice = room.configuration.maximumPlayers === 1;
    const draftMode = settingsDraft?.gameMode ?? (soloPractice ? "SoloPractice" : room.configuration.gameMode);
    const countdown = room.countdownEndsAt && roomState.serverTimestamp
      ? Math.max(0, Math.ceil((Date.parse(room.countdownEndsAt) - Date.parse(roomState.serverTimestamp)) / 1000))
      : null;
    const winner = snapshot?.outcome?.winnerPlayerId
      ? snapshot.players.find((player) => player.id === snapshot.outcome?.winnerPlayerId)
      : null;

    const header = (
      <header className="topbar">
        <a className="brand" href="#" onClick={(event) => { event.preventDefault(); leaveRoom(); }}>
          <span className="brand-mark">RA</span><span>Remote Arena</span>
        </a>
        <div className="topbar-right">
          <span className={`connection ${live ? "is-live" : ""}`}><i />{live ? "LIVE" : "RECONNECTING"}</span>
          <button className="button button-quiet" onClick={leaveRoom}>{watchId ? "Exit viewer" : "Leave room"}</button>
        </div>
      </header>
    );

    if (room.practiceLevel) {
      return <main className="app-shell game-shell practice-shell">
        {header}
        {error && <div className="notice" role="alert">{error.message}</div>}
        <PracticeRoom level={room.practiceLevel} room={room} snapshot={snapshot}
          token={host && !watchId ? session?.token : undefined} countdown={countdown} busy={busy}
          onAction={practiceAction} onStop={stopMatch} colors={playerColors}
          time={formatTime(snapshot?.remainingTime ?? room.configuration.matchTimeLimit)}>
          <ArenaCanvas map={map} snapshot={snapshot} coordinates />
        </PracticeRoom>
      </main>;
    }

    return (
      <main className="app-shell game-shell">
        {header}

        <section className="match-heading">
          <div>
            <p className="eyebrow">
              CLASSROOM ARENA <span>·</span> {soloPractice ? "SOLO PRACTICE" : room.configuration.gameMode === "Teams" ? "TEAM MATCH" : "FREE FOR ALL"}
              {!soloPractice && room.configuration.allowTileSharing && <> <span>·</span> TILE SHARING ON</>}
            </p>
            <h1>{room.name}</h1>
            <p className="muted">Room code <strong className="code-chip">{room.joinCode}</strong> <span className="inline-dot">·</span> {room.players.length} fighters</p>
            {(self || host) && (
              <p className="room-identity">{self ? "Playing as " : "Hosting as "}<strong>{self?.displayName ?? displayName.trim()}</strong></p>
            )}
          </div>
          <div className="match-timer">
            <span className="timer-label">{countdown !== null ? "MATCH STARTS IN" : snapshot?.status === "Finished" ? "MATCH COMPLETE" : "TIME REMAINING"}</span>
            <strong>{countdown !== null ? countdown : snapshot ? formatTime(snapshot.remainingTime) : "—:—"}</strong>
          </div>
        </section>

        {error && <div className={`notice ${error.tone ?? ""}`} role="alert">{error.message}</div>}

        {snapshot?.status === "Finished" && snapshot.outcome && (
          <section className="result-banner">
            <span className="result-icon">✦</span>
            <div>
              <span className="eyebrow">FINAL RESULT · {humanize(snapshot.outcome.reason)}</span>
              <h2>{snapshot.outcome.winningTeamId ? `Team ${snapshot.outcome.winningTeamId} wins` : winner ? `${winner.displayName} wins` : snapshot.players.length === 1 ? "Practice complete" : "Match finished"}</h2>
            </div>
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
                {(!lobby && snapshot?.players.length ? snapshot.players : room.players.map((member) => ({
                  id: member.studentId,
                  displayName: member.displayName,
                  teamId: member.teamId,
                  isAlive: true,
                  position: { x: 0, y: 0 },
                  facing: "Up" as const,
                  shotsFired: 0,
                  hits: 0,
                }))).map((player, index) => {
                  const isSelf = player.id === session?.studentId;
                  const isReady = room.players.find((member) => member.studentId === player.id)?.isReady;
                  return (
                    <div className={`roster-row ${player.isAlive ? "" : "is-eliminated"}`} key={player.id}>
                      <span className="player-avatar" style={{ "--player-color": playerColors[index % playerColors.length] } as React.CSSProperties}>{player.displayName.slice(0, 1).toUpperCase()}</span>
                      <span className="player-details">
                        <strong>{player.displayName}</strong>
                        <small>{isSelf && <span className="player-you">YOU · </span>}{player.teamId ? `TEAM ${player.teamId}` : lobby ? "IN THE LOBBY" : player.isAlive ? "IN THE ARENA" : "ELIMINATED"}</small>
                      </span>
                      {lobby ? (
                        <span className={`status-tag ${isReady ? "alive" : "not-ready"}`}>{isReady ? "READY" : "NOT READY"}</span>
                      ) : (
                        <span className={`status-tag ${player.isAlive ? "alive" : "dead"}`}>{player.isAlive ? "ALIVE" : "OUT"}</span>
                      )}
                    </div>
                  );
                })}
                {!room.players.length && <p className="empty-copy">Waiting for players to join.</p>}
              </div>
              {lobby && host && (
                <>
                  <section className="lobby-settings">
                    <span className="panel-kicker">ROOM SETTINGS</span>
                    <label>GAME MODE
                      <select value={draftMode} onChange={(event) => {
                        const mode = event.target.value;
                        setSettingsDraft((current) => {
                          if (!current) return current;
                          if (mode === "SoloPractice") return { ...current, gameMode: mode, maximumPlayers: 1 };
                          const maximumPlayers = current.maximumPlayers === 1
                            ? Math.max(2, room.configuration.maximumPlayers)
                            : current.maximumPlayers;
                          return { ...current, gameMode: mode, maximumPlayers };
                        });
                      }}>
                        <option value="FreeForAll">Free for all</option>
                        <option value="Teams">Teams</option>
                        <option value="SoloPractice" disabled={room.players.length > 1}>Solo practice</option>
                      </select>
                    </label>
                    <div className="setting-pair">
                      <label>PLAYER LIMIT<input type="number" min={draftMode === "SoloPractice" ? 1 : 2} max={16} disabled={draftMode === "SoloPractice"} value={settingsDraft?.maximumPlayers ?? room.configuration.maximumPlayers} onChange={(event) => setSettingsDraft((current) => current ? { ...current, maximumPlayers: Number(event.target.value) } : current)} /></label>
                      <label>MATCH SECONDS<input type="number" min={10} max={7200} value={durationSeconds(settingsDraft?.matchTimeLimit ?? room.configuration.matchTimeLimit)} onChange={(event) => setSettingsDraft((current) => current ? { ...current, matchTimeLimit: formatDuration(Number(event.target.value)) } : current)} /></label>
                    </div>
                    <div className="setting-pair">
                      <label>MOVE COOLDOWN · MS<input type="number" min={0} max={10000} step={25} value={durationMilliseconds(settingsDraft?.movementCooldown ?? room.configuration.movementCooldown)} onChange={(event) => setSettingsDraft((current) => current ? { ...current, movementCooldown: formatDuration(Number(event.target.value) / 1000) } : current)} /></label>
                      <label>ROTATE COOLDOWN · MS<input type="number" min={0} max={10000} step={25} value={durationMilliseconds(settingsDraft?.rotationCooldown ?? room.configuration.rotationCooldown)} onChange={(event) => setSettingsDraft((current) => current ? { ...current, rotationCooldown: formatDuration(Number(event.target.value) / 1000) } : current)} /></label>
                    </div>
                    <div className="setting-pair">
                      <label>SHOOT COOLDOWN · MS<input type="number" min={0} max={10000} step={25} value={durationMilliseconds(settingsDraft?.shootingCooldown ?? room.configuration.shootingCooldown)} onChange={(event) => setSettingsDraft((current) => current ? { ...current, shootingCooldown: formatDuration(Number(event.target.value) / 1000) } : current)} /></label>
                      <label>IDLE TIMEOUT · SEC<input type="number" min={1} max={600} disabled={draftMode === "SoloPractice"} value={durationSeconds(settingsDraft?.idleTimeout ?? room.configuration.idleTimeout)} onChange={(event) => setSettingsDraft((current) => current ? { ...current, idleTimeout: formatDuration(Number(event.target.value)) } : current)} /></label>
                    </div>
                    <label>PROJECTILE SPEED<input type="number" min={0.1} max={100} step={0.5} value={settingsDraft?.projectileSpeed ?? room.configuration.projectileSpeed} onChange={(event) => setSettingsDraft((current) => current ? { ...current, projectileSpeed: Number(event.target.value) } : current)} /></label>
                    <div>
                      <label className="check-setting">
                        <input type="checkbox" checked={settingsDraft?.friendlyFire ?? room.configuration.friendlyFire}
                          onChange={(event) => setSettingsDraft((current) => current ? { ...current, friendlyFire: event.target.checked } : current)} />
                        ALLOW FRIENDLY FIRE
                      </label>
                      <label className="check-setting">
                        <input type="checkbox" disabled={draftMode === "SoloPractice"}
                          checked={settingsDraft?.allowTileSharing ?? room.configuration.allowTileSharing}
                          onChange={(event) => setSettingsDraft((current) => current ? { ...current, allowTileSharing: event.target.checked } : current)} />
                        ALLOW AGENTS TO SHARE TILES
                      </label>
                    </div>
                    <button className="button button-quiet full-button" onClick={saveSettings} disabled={busy || !settingsDraft || !mapDraft || (draftMode !== "SoloPractice" && settingsDraft.maximumPlayers < 2) || room.players.length > settingsDraft.maximumPlayers || mapDraft.spawnPoints.length < settingsDraft.maximumPlayers}>Save settings</button>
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
                </>
              )}
              {lobby && self && (
                <>
                  <p className="host-note">{soloPractice
                    ? "Practice starts when you’re ready and runs until the match timer ends."
                    : <>Ready: {room.players.filter((player) => player.isReady).length}/{room.players.length}. The match starts after everyone is ready.</>}</p>
                  <button className={`button ${self.isReady ? "button-not-ready" : "button-ready"} full-button`} onClick={() => setReady(!self.isReady)} disabled={busy}>
                    {self.isReady ? "Not ready" : "I'm ready"}
                  </button>
                </>
              )}
              {lobby && host && !self && room.players.length < room.configuration.maximumPlayers && (
                <button className="button button-secondary full-button" onClick={() => joinRoom(room.joinCode)} disabled={busy}>
                  Join as a player
                </button>
              )}
              {host && !lobby && snapshot?.status === "Running" && (
                <button className="button button-danger full-button" onClick={stopMatch} disabled={busy}>
                  Stop match
                </button>
              )}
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
            <label>STUDENT ACCESS CODE<input autoComplete="off" autoCapitalize="characters" value={studentCode} onChange={(event) => setStudentCode(event.target.value)} placeholder="RAG-7K4M-P9Q2" /></label>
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

      <section className="practice-entry">
        <div><span className="panel-kicker">INDIVIDUAL PRACTICE</span>
          <h2>Train against a bot</h2>
          <p>Five levels, your own room and a live view of your code in action.</p>
        </div>
        <button className="button button-primary" disabled={busy || !session} onClick={openPractice}>My practice <span>↗</span></button>
      </section>

      <section className="room-actions">
        <div className="action-card create-card">
          <div className="action-icon">＋</div><span className="panel-kicker">HOST A GAME</span><h2>Start a new room</h2><p>Set up an arena and invite your classmates with a room code.</p>
          <label>ROOM NAME<input value={roomName} onChange={(event) => setRoomName(event.target.value)} maxLength={80} /></label>
          <label className="check-setting"><input type="checkbox" checked={joinAsPlayer} onChange={(event) => setJoinAsPlayer(event.target.checked)} /> JOIN AS A PLAYER</label>
          <button className="button button-primary full-button" disabled={busy || !session} onClick={createRoom}>{busy ? "Working…" : "Create room"} <span>↗</span></button>
        </div>
        <div className="action-card join-card">
          <div className="action-icon join-icon">⌁</div><span className="panel-kicker">JOIN YOUR CLASS</span><h2>Enter a room code</h2><p>Got a code from your host? Jump straight into the lobby.</p>
          <label>ROOM CODE<input value={joinCode} onChange={(event) => setJoinCode(event.target.value.toUpperCase())} placeholder="ABCD12" maxLength={12} /></label>
          <label>TEAM (OPTIONAL)<input value={joinTeam} onChange={(event) => setJoinTeam(event.target.value)} placeholder="A" maxLength={32} /></label>
          <button className="button button-secondary full-button" disabled={busy || !session || !joinCode.trim()} onClick={() => joinRoom(joinCode, joinTeam)}>{busy ? "Working…" : "Join room"} <span>↗</span></button>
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
