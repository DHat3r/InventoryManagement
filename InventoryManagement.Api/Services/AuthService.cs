using InventoryManagement.Api.DTOs;
using InventoryManagement.Api.Models;
using Microsoft.EntityFrameworkCore;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using BCrypt.Net;
using Microsoft.AspNetCore.Http;
using Microsoft.IdentityModel.Tokens;

namespace InventoryManagement.Api.Services;

/// <summary>
/// Servicio de autenticación (JWT + Refresh tokens + BCrypt)
/// </summary>
public interface IAuthService
{
    Task<LoginResponseDto?> LoginAsync(LoginDto dto, CancellationToken ct = default);
    Task<RefreshResponseDto?> RefreshAsync(string refreshToken, CancellationToken ct = default);
    Task<bool> RevokeRefreshTokenAsync(string refreshToken, CancellationToken ct = default);
    Task<UserInfoDto?> GetUserInfoAsync(int userId, CancellationToken ct = default);
    Task<bool> ChangePasswordAsync(int userId, ChangePasswordDto dto, CancellationToken ct = default);
    string HashPassword(string password);
    bool VerifyPassword(string password, string hash);
    string GenerateAccessToken(User user);
    string GenerateRefreshToken();
    string HashToken(string token);
}

public class AuthService : IAuthService
{
    private const int MaxFailedAttempts = 5;
    private const int LockMinutes = 15;

    // Hash de una clave al azar. Se verifica contra él cuando el usuario no existe, para que la
    // respuesta tarde lo mismo y no revele qué nombres de usuario hay.
    private static readonly string DummyHash =
        BCrypt.Net.BCrypt.HashPassword(Guid.NewGuid().ToString(), workFactor: 12);

    private readonly InventoryDbContext _db;
    private readonly IConfiguration _config;
    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly ILogger<AuthService> _logger;

    // Configuración JWT
    private readonly string _jwtSecret;
    private readonly string _jwtIssuer;
    private readonly string _jwtAudience;
    private readonly int _accessTokenMinutes;
    private readonly int _refreshTokenDays;

    public AuthService(
        InventoryDbContext db,
        IConfiguration config,
        IHttpContextAccessor httpContextAccessor,
        ILogger<AuthService> logger)
    {
        _db = db;
        _config = config;
        _httpContextAccessor = httpContextAccessor;
        _logger = logger;

        _jwtSecret = config["Jwt:Secret"] ?? throw new InvalidOperationException("Jwt:Secret no configurado");
        _jwtIssuer = config["Jwt:Issuer"] ?? "InventoryManagement.Api";
        _jwtAudience = config["Jwt:Audience"] ?? "InventoryManagement.Client";
        _accessTokenMinutes = config.GetValue<int>("Jwt:AccessTokenMinutes", 15);
        _refreshTokenDays = config.GetValue<int>("Jwt:RefreshTokenDays", 7);
    }

    public async Task<LoginResponseDto?> LoginAsync(LoginDto dto, CancellationToken ct = default)
    {
        var user = await _db.Users
            .FirstOrDefaultAsync(u => u.UserName == dto.UserName && u.IsActive, ct);

        var passwordIsValid = VerifyPassword(dto.Password, user?.PasswordHash ?? DummyHash);
        if (user is null) return null;

        // Va antes de contar el intento: si los fallos durante el bloqueo lo alargaran, cualquiera
        // podría dejar a alguien fuera indefinidamente.
        if (user.LockedUntil > DateTime.UtcNow)
        {
            _logger.LogWarning("🔒 Intento de login en cuenta bloqueada: {UserName}", user.UserName);
            return null;
        }

        if (!passwordIsValid)
        {
            await RegisterFailedAttemptAsync(user, ct);
            return null;
        }

        // Login exitoso: resetear intentos fallidos
        user.FailedLoginAttempts = 0;
        user.LockedUntil = null;
        user.LastLoginAt = DateTime.UtcNow;

        // Generar tokens
        var accessToken = GenerateAccessToken(user);
        var refreshToken = GenerateRefreshToken();
        var refreshTokenHash = HashToken(refreshToken);

        // Guardar refresh token
        var rt = new RefreshToken
        {
            UserId = user.Id,
            TokenHash = refreshTokenHash,
            ExpiresAt = DateTime.UtcNow.AddDays(_refreshTokenDays),
            CreatedAt = DateTime.UtcNow
        };
        _db.RefreshTokens.Add(rt);

        await _db.SaveChangesAsync(ct);

        _logger.LogInformation("✅ Login exitoso: {UserName} (Role: {Role})", user.UserName, user.Role);

        return new LoginResponseDto(
            AccessToken: accessToken,
            RefreshToken: refreshToken,
            ExpiresAt: DateTime.UtcNow.AddMinutes(_accessTokenMinutes),
            User: new UserInfoDto(
                user.Id, user.UserName, user.Rut, user.FullName, user.Role, user.IsActive,
                user.CreatedAt, user.LastLoginAt
            )
        );
    }

    /// <summary>
    /// Cuenta el intento en una sola sentencia, para que varios a la vez no se pisen entre sí.
    /// Un bloqueo ya vencido reinicia la cuenta: si no, un solo error volvería a bloquear.
    /// </summary>
    private async Task RegisterFailedAttemptAsync(User user, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        DateTime? lockedUntil = now.AddMinutes(LockMinutes);

        await _db.Users
            .Where(u => u.Id == user.Id && (u.LockedUntil == null || u.LockedUntil <= now))
            .ExecuteUpdateAsync(s => s
                .SetProperty(u => u.FailedLoginAttempts, u => u.LockedUntil == null ? u.FailedLoginAttempts + 1 : 1)
                .SetProperty(u => u.LockedUntil, u =>
                    u.LockedUntil == null && u.FailedLoginAttempts + 1 >= MaxFailedAttempts ? lockedUntil : null), ct);

        if (await _db.Users.AnyAsync(u => u.Id == user.Id && u.LockedUntil > now, ct))
            _logger.LogWarning("🔒 Usuario bloqueado por {Max} intentos fallidos: {UserName}", MaxFailedAttempts, user.UserName);
    }

    public async Task<RefreshResponseDto?> RefreshAsync(string refreshToken, CancellationToken ct = default)
    {
        var tokenHash = HashToken(refreshToken);

        var storedToken = await _db.RefreshTokens
            .Include(rt => rt.User)
            .FirstOrDefaultAsync(rt => rt.TokenHash == tokenHash, ct);

        if (storedToken is null || storedToken.User is null)
        {
            _logger.LogWarning("🔄 Refresh token desconocido");
            return null;
        }

        // Reuso: se presenta un token que ya se canjeó por otro. Va antes de revisar si está activo,
        // porque un token rotado está revocado. El logout no deja reemplazo y no cae aquí.
        if (storedToken.RevokedAt != null && storedToken.ReplacedByTokenHash != null)
        {
            _logger.LogWarning("🚨 Posible robo de refresh token detectado para usuario: {UserId}", storedToken.UserId);
            
            // Revocar toda la cadena de tokens del usuario
            var userTokens = await _db.RefreshTokens
                .Where(rt => rt.UserId == storedToken.UserId && rt.RevokedAt == null)
                .ToListAsync(ct);
            
            foreach (var t in userTokens)
            {
                t.RevokedAt = DateTime.UtcNow;
            }
            await _db.SaveChangesAsync(ct);
            return null;
        }

        if (!storedToken.IsActive || !storedToken.User.IsActive)
        {
            _logger.LogWarning("🔄 Refresh token expirado, revocado o de un usuario inactivo");
            return null;
        }

        // Rotación: revocar token actual y crear uno nuevo
        var newAccessToken = GenerateAccessToken(storedToken.User);
        var newRefreshToken = GenerateRefreshToken();
        var newRefreshTokenHash = HashToken(newRefreshToken);

        // La transacción evita que un fallo a medias revoque el token viejo sin guardar el nuevo.
        await using var transaction = await _db.Database.BeginTransactionAsync(ct);

        // El reemplazo se anota en el token viejo: el nuevo todavía no tiene sucesor. La condición
        // sobre RevokedAt deja pasar solo a una de varias renovaciones simultáneas.
        var rotated = await _db.RefreshTokens
            .Where(rt => rt.Id == storedToken.Id && rt.RevokedAt == null)
            .ExecuteUpdateAsync(s => s
                .SetProperty(rt => rt.RevokedAt, DateTime.UtcNow)
                .SetProperty(rt => rt.ReplacedByTokenHash, newRefreshTokenHash), ct);
        if (rotated == 0)
        {
            _logger.LogWarning("🔄 Renovación simultánea rechazada para usuario: {UserId}", storedToken.UserId);
            return null;
        }

        var newRt = new RefreshToken
        {
            UserId = storedToken.UserId,
            TokenHash = newRefreshTokenHash,
            ExpiresAt = DateTime.UtcNow.AddDays(_refreshTokenDays),
            CreatedAt = DateTime.UtcNow
        };
        _db.RefreshTokens.Add(newRt);

        await _db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        _logger.LogInformation("🔄 Refresh token rotado para usuario: {UserId}", storedToken.UserId);

        return new RefreshResponseDto(
            AccessToken: newAccessToken,
            RefreshToken: newRefreshToken,
            ExpiresAt: DateTime.UtcNow.AddMinutes(_accessTokenMinutes)
        );
    }

    public async Task<bool> RevokeRefreshTokenAsync(string refreshToken, CancellationToken ct = default)
    {
        var tokenHash = HashToken(refreshToken);
        var storedToken = await _db.RefreshTokens
            .FirstOrDefaultAsync(rt => rt.TokenHash == tokenHash, ct);

        if (storedToken is null) return false;

        storedToken.RevokedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);

        _logger.LogInformation("🚪 Refresh token revocado (logout): {UserId}", storedToken.UserId);
        return true;
    }

    public async Task<UserInfoDto?> GetUserInfoAsync(int userId, CancellationToken ct = default)
    {
        var user = await _db.Users
            .FirstOrDefaultAsync(u => u.Id == userId && u.IsActive, ct);

        return user is null ? null : new UserInfoDto(
            user.Id, user.UserName, user.Rut, user.FullName, user.Role, user.IsActive,
            user.CreatedAt, user.LastLoginAt
        );
    }

    public async Task<bool> ChangePasswordAsync(int userId, ChangePasswordDto dto, CancellationToken ct = default)
    {
        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct);
        if (user is null || !VerifyPassword(dto.CurrentPassword, user.PasswordHash))
            return false;

        user.PasswordHash = HashPassword(dto.NewPassword);
        user.UpdatedAt = DateTime.UtcNow;
        user.FailedLoginAttempts = 0;
        user.LockedUntil = null;

        // Revocar todos los refresh tokens del usuario (forzar re-login)
        var userTokens = await _db.RefreshTokens
            .Where(rt => rt.UserId == userId && rt.RevokedAt == null)
            .ToListAsync(ct);
        foreach (var t in userTokens) t.RevokedAt = DateTime.UtcNow;

        await _db.SaveChangesAsync(ct);
        _logger.LogInformation("🔐 Password cambiado y tokens revocados para usuario: {UserId}", userId);
        return true;
    }

    public string HashPassword(string password)
        => BCrypt.Net.BCrypt.HashPassword(password, workFactor: 12);

    public bool VerifyPassword(string password, string hash)
        => BCrypt.Net.BCrypt.Verify(password, hash);

    public string GenerateAccessToken(User user)
    {
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_jwtSecret));
        var creds = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);

        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
            new(JwtRegisteredClaimNames.UniqueName, user.UserName),
            new(ClaimTypes.Role, user.Role.ToString()),
            new("fullName", user.FullName),
            new("rut", user.Rut ?? string.Empty)
        };

        var token = new JwtSecurityToken(
            issuer: _jwtIssuer,
            audience: _jwtAudience,
            claims: claims,
            expires: DateTime.UtcNow.AddMinutes(_accessTokenMinutes),
            signingCredentials: creds
        );

        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    public string GenerateRefreshToken()
    {
        var bytes = new byte[64];
        using var rng = RandomNumberGenerator.Create();
        rng.GetBytes(bytes);
        return Convert.ToBase64String(bytes);
    }

    public string HashToken(string token)
    {
        using var sha256 = SHA256.Create();
        var bytes = sha256.ComputeHash(Encoding.UTF8.GetBytes(token));
        return Convert.ToBase64String(bytes);
    }
}