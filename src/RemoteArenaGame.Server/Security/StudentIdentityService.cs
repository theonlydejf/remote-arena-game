using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using RemoteArenaGame.Server.Persistence;

namespace RemoteArenaGame.Server.Security;

public sealed class StudentIdentityService(IDbContextFactory<ArenaDbContext> contextFactory)
{
    private const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";
    public const int TokenLifetimeSeconds = 12 * 60 * 60;
    private static readonly TimeSpan TokenLifetime = TimeSpan.FromSeconds(TokenLifetimeSeconds);
    private readonly ConcurrentDictionary<string, StudentSession> sessions = new(StringComparer.Ordinal);

    public async Task<(string StudentId, string Code)> CreateCodeAsync(string? label, CancellationToken cancellationToken)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var student = new StudentRecord
        {
            Label = string.IsNullOrWhiteSpace(label) ? null : label.Trim()
        };
        var code = CreateAccessCode();
        student.Credentials.Add(new StudentCredentialRecord { CodeHash = HashCode(code) });
        db.Students.Add(student);
        await db.SaveChangesAsync(cancellationToken);
        return (student.Id, code);
    }

    public async Task<string> ReplaceCodeAsync(string studentId, CancellationToken cancellationToken)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var student = await db.Students.Include(s => s.Credentials)
            .SingleOrDefaultAsync(s => s.Id == studentId, cancellationToken);
        if (student is null)
            throw new KeyNotFoundException($"Unknown student '{studentId}'.");

        var now = DateTimeOffset.UtcNow;
        foreach (var credential in student.Credentials.Where(c => c.RevokedAt is null))
            credential.RevokedAt = now;
        var code = CreateAccessCode();
        student.Credentials.Add(new StudentCredentialRecord { CodeHash = HashCode(code) });
        await db.SaveChangesAsync(cancellationToken);
        foreach (var session in sessions.Where(s => s.Value.StudentId == studentId).ToArray())
            sessions.TryRemove(session.Key, out _);
        return code;
    }

    public async Task<bool> RevokeAsync(string studentId, CancellationToken cancellationToken)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var credentials = await db.StudentCredentials
            .Where(c => c.StudentId == studentId && c.RevokedAt == null)
            .ToListAsync(cancellationToken);
        if (credentials.Count == 0)
            return false;

        var now = DateTimeOffset.UtcNow;
        foreach (var credential in credentials)
            credential.RevokedAt = now;
        await db.SaveChangesAsync(cancellationToken);

        foreach (var session in sessions.Where(s => s.Value.StudentId == studentId).ToArray())
            sessions.TryRemove(session.Key, out _);
        return true;
    }

    public async Task<(string Token, string StudentId)?> AuthenticateAsync(
        string code,
        CancellationToken cancellationToken)
    {
        var trimmed = code?.Trim();
        if (!IsAccessCodeShapeValid(trimmed))
            return null;

        var hash = HashCode(trimmed!.ToUpperInvariant());
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var credential = await db.StudentCredentials
            .Where(c => c.CodeHash == hash && c.RevokedAt == null)
            .Select(c => new { c.Id, c.StudentId })
            .SingleOrDefaultAsync(cancellationToken);
        if (credential is null)
            return null;

        PruneExpiredSessions();

        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
        sessions[token] = new StudentSession(credential.StudentId, credential.Id, DateTimeOffset.UtcNow.Add(TokenLifetime));
        return (token, credential.StudentId);
    }

    public bool TryResolve(string token, out string studentId)
    {
        studentId = "";
        if (!sessions.TryGetValue(token, out var session))
            return false;
        if (session.ExpiresAt <= DateTimeOffset.UtcNow)
        {
            sessions.TryRemove(token, out _);
            return false;
        }

        studentId = session.StudentId;
        return true;
    }

    public async Task<string?> ResolveActiveAsync(string token, CancellationToken cancellationToken)
    {
        if (!sessions.TryGetValue(token, out var session))
            return null;
        if (session.ExpiresAt <= DateTimeOffset.UtcNow)
        {
            sessions.TryRemove(token, out _);
            return null;
        }

        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var isActive = await db.StudentCredentials
            .AnyAsync(c => c.Id == session.CredentialId && c.RevokedAt == null, cancellationToken);
        if (!isActive)
        {
            sessions.TryRemove(token, out _);
            return null;
        }

        return session.StudentId;
    }

    private void PruneExpiredSessions()
    {
        var now = DateTimeOffset.UtcNow;
        foreach (var entry in sessions)
        {
            if (entry.Value.ExpiresAt <= now)
                sessions.TryRemove(entry.Key, out _);
        }
    }

    private static string CreateAccessCode()
    {
        Span<char> chars = stackalloc char[12];
        for (var index = 0; index < chars.Length; index++)
            chars[index] = Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)];
        return $"RAG-{new string(chars[..4])}-{new string(chars.Slice(4, 4))}-{new string(chars.Slice(8, 4))}";
    }

    private static bool IsAccessCodeShapeValid(string? code) =>
        code is { Length: 18 } &&
        code.StartsWith("RAG-", StringComparison.OrdinalIgnoreCase) &&
        code[8] == '-' &&
        code[13] == '-';

    private static string HashCode(string code) =>
        Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(code)));

    private sealed record StudentSession(string StudentId, long CredentialId, DateTimeOffset ExpiresAt);
}
