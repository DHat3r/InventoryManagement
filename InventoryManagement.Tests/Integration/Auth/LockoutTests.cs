using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using InventoryManagement.Api.Common;
using InventoryManagement.Api.DTOs;
using InventoryManagement.Api.Models;
using InventoryManagement.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace InventoryManagement.Tests.Integration.Auth;

/// <summary>Bloqueo por intentos fallidos y renovaciones simultáneas.</summary>
public class LockoutTests : IntegrationTestBase
{
    private const string Password = "Clave123!";

    public LockoutTests(TestWebApplicationFactory factory) : base(factory)
    {
    }

    private async Task CreateUserAsync(string userName)
    {
        var response = await Client.PostAsJsonAsync("/api/users", new CreateUserDto(
            userName, Password, "Persona de prueba", null, UserRole.Comprador), JsonOptions);
        response.StatusCode.Should().Be(HttpStatusCode.Created);
    }

    private async Task<HttpStatusCode> LoginAsync(string userName, string password)
        => (await Client.PostAsJsonAsync("/api/auth/login", new LoginDto(userName, password))).StatusCode;

    private async Task FailLoginsAsync(string userName, int times)
    {
        for (var i = 0; i < times; i++)
            (await LoginAsync(userName, "incorrecta")).Should().Be(HttpStatusCode.Unauthorized);
    }

    private async Task<T> WithDbAsync<T>(Func<InventoryDbContext, Task<T>> action)
    {
        using var scope = Factory.Services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<InventoryDbContext>());
    }

    private Task<User> GetUserAsync(string userName)
        => WithDbAsync(db => db.Users.AsNoTracking().SingleAsync(u => u.UserName == userName));

    /// <summary>Simula que ya pasaron los 15 minutos.</summary>
    private Task<int> ExpireLockAsync(string userName)
        => WithDbAsync(db => db.Users.Where(u => u.UserName == userName)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.LockedUntil, DateTime.UtcNow.AddSeconds(-1))));

    [Fact]
    public async Task FiveFailures_LockTheAccount_EvenWithTheRightPassword()
    {
        await CreateUserAsync("bloqueada");
        await FailLoginsAsync("bloqueada", 4);
        (await GetUserAsync("bloqueada")).LockedUntil.Should().BeNull();

        await FailLoginsAsync("bloqueada", 1);

        (await LoginAsync("bloqueada", Password)).Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task ExpiredLock_LetsTheUserInAndResetsTheCounter()
    {
        await CreateUserAsync("vencido");
        await FailLoginsAsync("vencido", 5);
        await ExpireLockAsync("vencido");

        (await LoginAsync("vencido", Password)).Should().Be(HttpStatusCode.OK);

        var user = await GetUserAsync("vencido");
        user.FailedLoginAttempts.Should().Be(0);
        user.LockedUntil.Should().BeNull();
    }

    [Fact]
    public async Task OneFailureAfterAnExpiredLock_DoesNotLockAgain()
    {
        await CreateUserAsync("segunda");
        await FailLoginsAsync("segunda", 5);
        await ExpireLockAsync("segunda");

        await FailLoginsAsync("segunda", 1);

        (await LoginAsync("segunda", Password)).Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task FailuresDuringTheLock_DoNotExtendIt()
    {
        await CreateUserAsync("insistente");
        await FailLoginsAsync("insistente", 5);
        var lockedUntil = (await GetUserAsync("insistente")).LockedUntil;

        await FailLoginsAsync("insistente", 3);

        (await GetUserAsync("insistente")).LockedUntil.Should().Be(lockedUntil);
    }

    [Fact]
    public async Task SimultaneousFailures_AreAllCounted()
    {
        await CreateUserAsync("paralela");

        await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => LoginAsync("paralela", "incorrecta")));

        (await GetUserAsync("paralela")).LockedUntil.Should().NotBeNull();
    }

    [Fact]
    public async Task SimultaneousRefreshes_OfTheSameToken_OnlyOneSucceeds()
    {
        await CreateUserAsync("renueva");
        var login = await Client.PostAsJsonAsync("/api/auth/login", new LoginDto("renueva", Password));
        var token = (await login.Content.ReadFromJsonAsync<ApiResponse<LoginResponseDto>>(JsonOptions))!.Data!.RefreshToken;

        var responses = await Task.WhenAll(Enumerable.Range(0, 8)
            .Select(_ => Client.PostAsJsonAsync("/api/auth/refresh", new RefreshTokenDto(token))));

        responses.Count(r => r.StatusCode == HttpStatusCode.OK).Should().Be(1);
    }
}
