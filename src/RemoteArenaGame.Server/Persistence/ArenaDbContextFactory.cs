using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace RemoteArenaGame.Server.Persistence;

public sealed class ArenaDbContextFactory : IDesignTimeDbContextFactory<ArenaDbContext>
{
    public ArenaDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("ARENA_CONNECTION_STRING")
            ?? "Data Source=remote-arena.db";
        var options = new DbContextOptionsBuilder<ArenaDbContext>()
            .UseSqlite(connectionString)
            .Options;
        return new ArenaDbContext(options);
    }
}
