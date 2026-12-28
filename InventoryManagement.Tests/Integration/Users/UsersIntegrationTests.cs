using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using InventoryManagement.Api.Common;
using InventoryManagement.Api.DTOs;
using InventoryManagement.Api.Models;
using InventoryManagement.Tests.Infrastructure;
using Xunit;

namespace InventoryManagement.Tests.Integration.Users;

public class UsersIntegrationTests : IntegrationTestBase
{
    public UsersIntegrationTests(TestWebApplicationFactory factory) : base(factory)
    {
    }

    private async Task<UserInfoDto> CreateBuyerAsync(string userName)
    {
        var response = await Client.PostAsJsonAsync("/api/users", new CreateUserDto(
            userName, "Clave123!", "Persona de prueba", null, UserRole.Comprador), JsonOptions);
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var result = await response.Content.ReadFromJsonAsync<ApiResponse<UserInfoDto>>(JsonOptions);
        return result!.Data!;
    }

    private async Task<UserInfoDto> GetUserAsync(int id)
    {
        var result = await Client.GetFromJsonAsync<ApiResponse<UserInfoDto>>($"/api/users/{id}", JsonOptions);
        return result!.Data!;
    }

    private async Task<UserInfoDto> GetMeAsync()
    {
        var result = await Client.GetFromJsonAsync<ApiResponse<UserInfoDto>>("/api/auth/me", JsonOptions);
        return result!.Data!;
    }

    [Fact]
    public async Task CreateUser_DuplicatedUserName_ReturnsBadRequest()
    {
        await CreateBuyerAsync("repetido");

        var response = await Client.PostAsJsonAsync("/api/users", new CreateUserDto(
            "repetido", "Clave123!", "Otra persona", null, UserRole.Comprador), JsonOptions);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task UpdateUser_KeepingItsUserName_Succeeds()
    {
        var user = await CreateBuyerAsync("conserva");

        var response = await Client.PutAsJsonAsync($"/api/users/{user.Id}",
            new UpdateUserDto("conserva", UserRole.Comprador, null, "Nombre nuevo"), JsonOptions);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await GetUserAsync(user.Id)).FullName.Should().Be("Nombre nuevo");
    }

    [Fact]
    public async Task UpdateUser_WithoutFullName_KeepsTheCurrentOne()
    {
        var user = await CreateBuyerAsync("sinnombre");

        var response = await Client.PutAsJsonAsync($"/api/users/{user.Id}",
            new UpdateUserDto("sinnombre"), JsonOptions);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await GetUserAsync(user.Id)).FullName.Should().Be("Persona de prueba");
    }

    [Fact]
    public async Task UpdateUser_UserNameOfAnotherUser_ReturnsBadRequest()
    {
        await CreateBuyerAsync("ocupado");
        var user = await CreateBuyerAsync("quierecambiar");

        var response = await Client.PutAsJsonAsync($"/api/users/{user.Id}",
            new UpdateUserDto("ocupado"), JsonOptions);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task DeleteUser_OwnAccount_IsRejected()
    {
        var me = await GetMeAsync();

        var response = await Client.DeleteAsync($"/api/users/{me.Id}");

        response.IsSuccessStatusCode.Should().BeFalse();
        (await GetUserAsync(me.Id)).IsActive.Should().BeTrue();
    }

    [Fact]
    public async Task UpdateUser_RemovingOwnAdminRole_IsRejected()
    {
        var me = await GetMeAsync();

        var response = await Client.PutAsJsonAsync($"/api/users/{me.Id}",
            new UpdateUserDto(me.UserName, UserRole.Comprador), JsonOptions);

        response.IsSuccessStatusCode.Should().BeFalse();
        (await GetUserAsync(me.Id)).Role.Should().Be(UserRole.Admin);
    }

    [Fact]
    public async Task GetUsers_AsBuyer_ReturnsForbidden()
    {
        var buyer = await CreateClientForRoleAsync(UserRole.Comprador, "curioso", "");

        var response = await buyer.GetAsync("/api/users");

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }
}
