import { join } from "node:path";
import { tmpdir } from "node:os";

export const testDatabasePath = process.env.ARENA_E2E_DB_PATH
  ?? join(tmpdir(), "remote-arena-game-e2e.db");
export const testDatabaseConnectionString = `Data Source=${testDatabasePath}`;
