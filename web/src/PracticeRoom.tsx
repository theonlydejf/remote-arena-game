import { useEffect, useState, type ReactNode } from "react";
import { api, type PracticeLevel, type Room, type Snapshot } from "./api";

const levels: { id: PracticeLevel; title: string; objective: string }[] = [
  { id: "FixedTarget", title: "Fixed target",
    objective: "Move into the same row or column as the stationary bot. Turn toward it and fire." },
  { id: "RandomTarget", title: "Random target",
    objective: "Find the bot in the room snapshot and line up a shot. It starts on a different tile each attempt." },
  { id: "Patrol", title: "Moving patrol",
    objective: "Predict where the bot will be when your shot arrives. It moves vertically every half second." },
  { id: "Turret", title: "Rotating turret",
    objective: "Dodge the turret and hit it first. After three seconds it fires up, then clockwise once per second." },
  { id: "ShootingPatrol", title: "Shooting patrol",
    objective: "Intercept a moving bot. It patrols vertically and fires left every second after a three-second delay." },
];

type Progress = { level: PracticeLevel; completions: number; bestSeconds: number };

type PracticeProps = {
  level: PracticeLevel;
  room: Room;
  snapshot: Snapshot | null;
  token?: string;
  time: string;
  countdown: number | null;
  busy: boolean;
  onAction: (action: "start" | "retry" | PracticeLevel) => void;
  onStop: () => void;
  colors: string[];
  children: ReactNode;
};

function PracticeAccess({ room }: { room: Room }) {
  const [copied, setCopied] = useState(false);
  const [showLink, setShowLink] = useState(false);
  const link = `${location.origin}${location.pathname}#watch=${room.roomId}`;
  const copyLink = async () => {
    try {
      await navigator.clipboard.writeText(link);
      setCopied(true);
      window.setTimeout(() => setCopied(false), 2500);
    } catch {
      // Clipboard access may be unavailable on a classroom HTTP server.
      setShowLink(true);
    }
  };

  return <section className="side-card practice-access">
    <span className="panel-kicker">PERSONAL ROOM CODE</span>
    <strong className="code-chip">{room.joinCode}</strong>
    <p>Use this code with your student sign-in in C# or Python. It stays the same across levels.</p>
    <button className="button button-secondary full-button" onClick={copyLink}>
      {copied ? "Watch link copied" : "Copy watch link"}
    </button>
    {showLink && <input aria-label="Read-only watch link" readOnly value={link} onFocus={(event) => event.target.select()} />}
    <small>Anyone with the link can watch this room. Your progress stays private.</small>
  </section>;
}

export function PracticeRoom({ level, room, snapshot, token, time, countdown, busy,
  onAction, onStop, colors, children }: PracticeProps) {
  const [progress, setProgress] = useState<Progress[]>([]);
  const [progressError, setProgressError] = useState(false);
  const index = levels.findIndex((entry) => entry.id === level);
  const selected = levels[index];
  const running = room.status === "Running";
  const finished = room.status === "Finished";
  const outcome = snapshot?.outcome;
  const won = outcome?.winnerPlayerId === room.hostStudentId;
  const result = won ? "Level complete" : outcome?.reason === "TimeLimit" ? "Time ran out"
    : outcome?.reason === "AdministrativeTermination" ? "Attempt stopped" : "Bot wins";
  const status = countdown !== null ? "Starting in" : running ? "Time left" : finished ? "Time used" : "Time limit";

  useEffect(() => {
    if (!token) return;
    let active = true;
    void api<Progress[]>("/api/v1/practice/progress", token).then((data) => {
      if (active) { setProgress(data); setProgressError(false); }
    }).catch(() => { if (active) setProgressError(true); });
    return () => { active = false; };
  }, [token, finished]);

  return <>
    <section className="match-heading">
      <div>
        <p className="eyebrow">{token ? "My practice" : "Watching practice · Read only"} <span>·</span> Level {index + 1} of {levels.length}</p>
        <h1>{selected.title}</h1>
        <p className="practice-objective">{selected.objective}</p>
      </div>
      <div className="match-timer">
        <span className="timer-label">{status.toUpperCase()}</span>
        <strong>{countdown ?? (finished && outcome ? seconds(outcome.duration) : time)}</strong>
      </div>
    </section>
    <section className="game-layout">
      <div className="arena-panel">
        <div className="panel-heading practice-controls">
          <div aria-live="polite">
            <span className="panel-kicker">{finished ? "RESULT" : running ? "ATTEMPT IN PROGRESS" : "STARTING POSITIONS"}</span>
            <h2>{finished ? result : running ? "Live arena" : countdown !== null ? "Get ready" : "Arena preview"}</h2>
          </div>
          {token && <div className="practice-buttons">
            {(running || countdown !== null) && <button className="button button-danger" onClick={onStop} disabled={busy}>
              {running ? "Stop" : "Cancel"}
            </button>}
            {countdown === null && <button className="button button-primary" disabled={busy || !snapshot}
              onClick={() => onAction(running || finished ? "retry" : "start")}>
              {running || finished ? "Retry" : "Start practice"}
            </button>}
          </div>}
        </div>
        {children}
        <div className="practice-agents">
          {snapshot?.players.map((player, i) => <div key={player.id}>
            <strong><i style={{ backgroundColor: colors[i] }} />
              {player.id === room.hostStudentId ? (token ? "Your agent" : player.displayName) : "Practice bot"}
              {!player.isAlive && <small>OUT</small>}
            </strong>
            <span>({player.position.x}, {player.position.y}) · Facing {player.facing}</span>
            <small>{player.shotsFired} shots · {player.hits} hits</small>
          </div>)}
        </div>
      </div>
      <aside className="side-column practice-side">
        {token ? <>
          <section className="side-card">
            <div className="panel-heading"><h2>Levels</h2><span className="panel-kicker">{progress.length} / {levels.length} COMPLETE</span></div>
            <div className="practice-levels">
              {levels.map((entry, order) => {
                const record = progress.find((p) => p.level === entry.id);
                return <button key={entry.id} aria-pressed={entry.id === level}
                  disabled={busy || running || countdown !== null} onClick={() => onAction(entry.id)}>
                  <span>{String(order + 1).padStart(2, "0")}</span>
                  <strong>{entry.title}</strong>
                  {record && <small title={`${record.completions} completed`}>✓ {record.bestSeconds.toFixed(2)}s</small>}
                </button>;
              })}
            </div>
            <p className="practice-hint">{progressError ? "Unable to load your personal bests." :
              running || countdown !== null ? "Stop this attempt to switch levels." : "Choose any level. Times show your fastest wins."}</p>
          </section>
          <PracticeAccess room={room} />
        </> : <section className="side-card practice-access">
          <span className="panel-kicker">SPECTATOR VIEW</span>
          <h2>{room.players[0]?.displayName}</h2>
          <p>Follow the student’s code live. The first hit ends the attempt. The board updates automatically when they retry or switch levels.</p>
        </section>}
      </aside>
    </section>
  </>;
}

function seconds(duration: string) {
  const [hours, minutes, value] = duration.split(":").map(Number);
  return (hours * 3600 + minutes * 60 + value).toFixed(2) + "s";
}
