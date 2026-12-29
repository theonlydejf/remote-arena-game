using Microsoft.EntityFrameworkCore;
using RemoteArenaGame.Core;

namespace RemoteArenaGame.Server.Persistence;

public sealed class ArenaDbContext(DbContextOptions<ArenaDbContext> options) : DbContext(options)
{
    public DbSet<StudentRecord> Students => Set<StudentRecord>();
    public DbSet<StudentCredentialRecord> StudentCredentials => Set<StudentCredentialRecord>();
    public DbSet<RoomRecord> Rooms => Set<RoomRecord>();
    public DbSet<RoomMembershipRecord> RoomMemberships => Set<RoomMembershipRecord>();
    public DbSet<MatchRecord> Matches => Set<MatchRecord>();
    public DbSet<MatchParticipantRecord> MatchParticipants => Set<MatchParticipantRecord>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<StudentRecord>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Label).HasMaxLength(80);
            entity.HasMany(x => x.Credentials).WithOne().HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<StudentCredentialRecord>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.HasIndex(x => x.CodeHash).IsUnique();
            entity.Property(x => x.CodeHash).HasMaxLength(64).IsRequired();
        });

        modelBuilder.Entity<RoomRecord>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.HasIndex(x => x.JoinCode).IsUnique();
            entity.HasIndex(x => x.HostStudentId).IsUnique().HasFilter("PracticeLevel IS NOT NULL");
            entity.Property(x => x.JoinCode).HasMaxLength(6).IsRequired();
            entity.Property(x => x.Name).HasMaxLength(80).IsRequired();
            entity.Property(x => x.Status).HasMaxLength(16).IsRequired();
            entity.HasMany(x => x.Members).WithOne().HasForeignKey(x => x.RoomId).OnDelete(DeleteBehavior.Cascade);
            entity.HasMany(x => x.Matches).WithOne().HasForeignKey(x => x.RoomId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<RoomMembershipRecord>(entity =>
        {
            entity.HasKey(x => new { x.RoomId, x.StudentId });
            entity.Property(x => x.DisplayName).HasMaxLength(32).IsRequired();
            entity.Property(x => x.TeamId).HasMaxLength(32);
        });

        modelBuilder.Entity<MatchRecord>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.HasIndex(x => x.RoomId);
            entity.Property(x => x.EndReason).HasMaxLength(40);
            entity.Property(x => x.WinnerStudentId).HasMaxLength(64);
            entity.Property(x => x.WinningTeamId).HasMaxLength(32);
            entity.HasMany(x => x.Participants).WithOne().HasForeignKey(x => x.MatchId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<MatchParticipantRecord>(entity =>
        {
            entity.HasKey(x => new { x.MatchId, x.StudentId });
            entity.Property(x => x.DisplayName).HasMaxLength(32).IsRequired();
            entity.Property(x => x.TeamId).HasMaxLength(32);
            entity.Property(x => x.EliminationReason).HasMaxLength(40);
        });
    }
}

public sealed class StudentRecord
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string? Label { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public List<StudentCredentialRecord> Credentials { get; set; } = [];
}

public sealed class StudentCredentialRecord
{
    public long Id { get; set; }
    public string StudentId { get; set; } = "";
    public string CodeHash { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? RevokedAt { get; set; }
}

public sealed class RoomRecord
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string JoinCode { get; set; } = "";
    public string HostStudentId { get; set; } = "";
    public string Name { get; set; } = "";
    public string Status { get; set; } = "Waiting";
    public string ConfigurationJson { get; set; } = "";
    public string MapJson { get; set; } = "";
    public PracticeLevel? PracticeLevel { get; set; }
    public string? PracticeResultJson { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public List<RoomMembershipRecord> Members { get; set; } = [];
    public List<MatchRecord> Matches { get; set; } = [];
}

public sealed class RoomMembershipRecord
{
    public string RoomId { get; set; } = "";
    public string StudentId { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string? TeamId { get; set; }
    public DateTimeOffset JoinedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class MatchRecord
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string RoomId { get; set; } = "";
    public DateTimeOffset StartedAt { get; set; }
    public PracticeLevel? PracticeLevel { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public long DurationTicks { get; set; }
    public string? WinnerStudentId { get; set; }
    public string? WinningTeamId { get; set; }
    public string? EndReason { get; set; }
    public string ConfigurationJson { get; set; } = "";
    public List<MatchParticipantRecord> Participants { get; set; } = [];
}

public sealed class MatchParticipantRecord
{
    public string MatchId { get; set; } = "";
    public string StudentId { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string? TeamId { get; set; }
    public int ShotsFired { get; set; }
    public int Hits { get; set; }
    public int QualifyingActions { get; set; }
    public string? EliminationReason { get; set; }
    public long SurvivalTicks { get; set; }
    public int EliminationOrder { get; set; }
}
