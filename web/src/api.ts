/// <reference types="vite/client" />

export type Point = { x: number; y: number };
export type Player = {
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
export type Projectile = {
  id: number;
  ownerPlayerId: string;
  position: { x: number; y: number };
  direction: "Up" | "Right" | "Down" | "Left";
  speed: number;
};
export type Snapshot = {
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
export type PracticeLevel = "FixedTarget" | "RandomTarget" | "Patrol" | "Turret" | "ShootingPatrol";
export type Room = {
  practiceLevel?: PracticeLevel | null;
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
    allowTileSharing: boolean;
  };
  players: Array<{ studentId: string; displayName: string; teamId?: string | null; isHost: boolean; isReady: boolean }>;
  activeMatchId?: string | null;
  countdownEndsAt?: string | null;
};
export type RoomState = { room: Room; state: Snapshot | null; serverTimestamp?: string };
export type MapInfo = { width: number; height: number; obstacles: Point[]; spawnPoints: Point[] };
export type Session = { token: string; studentId: string };
export type UiError = { message: string; tone?: "warning" | "error" };

export const API_URL = import.meta.env.VITE_ARENA_API_URL ?? (import.meta.env.DEV ? "http://localhost:8080" : "");
export async function api<T>(
  path: string,
  token: string,
  method = "GET",
  payload?: unknown,
): Promise<T> {
  const response = await fetch(`${API_URL}${path}`, {
    method,
    headers: {
      ...(token ? { Authorization: `Bearer ${token}` } : {}),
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
