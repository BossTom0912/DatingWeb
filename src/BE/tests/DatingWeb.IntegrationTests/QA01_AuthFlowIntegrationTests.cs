using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using DatingWeb.Application.Common;
using DatingWeb.Contracts.Auth;
using DatingWeb.Contracts.Common;
using DatingWeb.IntegrationTests.Fixtures;
using Xunit;

namespace DatingWeb.IntegrationTests;

public class QA01_AuthFlowIntegrationTests : IClassFixture<SqlServerDatabaseFixture>
{
    private readonly SqlServerDatabaseFixture _dbFixture;

    public QA01_AuthFlowIntegrationTests(SqlServerDatabaseFixture dbFixture)
    {
        _dbFixture = dbFixture;
    }

    [Fact]
    public async Task QA01_EndToEndAuthLifecycle_RegisterVerifyLoginMeRefreshLogout()
    {
        _dbFixture.AssertAvailable();

        using var factory = new CustomWebApplicationFactory(_dbFixture);
        var client = factory.CreateClient();

        var unique = Guid.NewGuid().ToString("N")[..8];
        var email = $"qa01_{unique}@example.com";
        var username = $"user_{unique}";
        var password = "StrongPassword@123!";
        var displayName = $"QA01 User {unique}";

        // 1. Register
        var registerResponse = await client.PostAsJsonAsync("/api/auth/register", new RegisterRequest(
            email,
            username,
            password,
            displayName));

        Assert.Equal(HttpStatusCode.Created, registerResponse.StatusCode);
        var registerResult = await registerResponse.Content.ReadFromJsonAsync<ApiResponse<EmailVerificationDispatchResponse>>();
        Assert.NotNull(registerResult);
        Assert.True(registerResult.IsSuccess);

        // 2. Retrieve verification OTP from TestEmailSender
        var otp = factory.EmailSender.GetLastVerificationCode(email);
        Assert.NotNull(otp);
        Assert.Equal(6, otp.Length);

        // 3. Verify Email
        var verifyResponse = await client.PostAsJsonAsync("/api/auth/verify-email", new VerifyEmailRequest(
            email,
            otp));

        Assert.Equal(HttpStatusCode.OK, verifyResponse.StatusCode);

        // 4. Login
        var loginResponse = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(
            email,
            password));

        Assert.Equal(HttpStatusCode.OK, loginResponse.StatusCode);
        var loginResult = await loginResponse.Content.ReadFromJsonAsync<ApiResponse<AuthTokenResponse>>();
        Assert.NotNull(loginResult?.Data);

        var accessToken = loginResult.Data.AccessToken;
        var refreshToken = loginResult.Data.RefreshToken;
        Assert.False(string.IsNullOrWhiteSpace(accessToken));
        Assert.False(string.IsNullOrWhiteSpace(refreshToken));

        // 5. Auth Me with Bearer token
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        var meResponse = await client.GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.OK, meResponse.StatusCode);
        var meResult = await meResponse.Content.ReadFromJsonAsync<ApiResponse<CurrentUserResponse>>();
        Assert.NotNull(meResult?.Data);
        Assert.Equal(email, meResult.Data.Email);
        Assert.Contains(meResult.Data.Permissions, p => p.Contains("Profile") || p.Contains("User"));

        // 6. Refresh Token rotation
        var refreshResponse = await client.PostAsJsonAsync("/api/auth/refresh", new RefreshTokenRequest(refreshToken));
        Assert.Equal(HttpStatusCode.OK, refreshResponse.StatusCode);
        var refreshResult = await refreshResponse.Content.ReadFromJsonAsync<ApiResponse<AuthTokenResponse>>();
        Assert.NotNull(refreshResult?.Data);
        Assert.NotEqual(refreshToken, refreshResult.Data.RefreshToken); // Rotated!

        var newAccessToken = refreshResult.Data.AccessToken;
        var newRefreshToken = refreshResult.Data.RefreshToken;

        // 7. Refresh token reuse detection: old refreshToken must fail with 409 Conflict (AUTH_REFRESH_TOKEN_REUSED),
        //    rotate SecurityStamp, revoke active tokens, and immediately reject existing access tokens with 401.
        var reuseResponse = await client.PostAsJsonAsync("/api/auth/refresh", new RefreshTokenRequest(refreshToken));
        Assert.Equal(HttpStatusCode.Conflict, reuseResponse.StatusCode);
        var reuseResult = await reuseResponse.Content.ReadFromJsonAsync<ApiResponse<AuthTokenResponse>>();
        Assert.Equal(ErrorCodes.AuthRefreshTokenReused, reuseResult?.Errors.FirstOrDefault()?.Code);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        var oldAccessMeResponse = await client.GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.Unauthorized, oldAccessMeResponse.StatusCode);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", newAccessToken);
        var rotatedAccessMeResponse = await client.GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.Unauthorized, rotatedAccessMeResponse.StatusCode);

        var revokedNewRefreshResponse = await client.PostAsJsonAsync("/api/auth/refresh", new RefreshTokenRequest(newRefreshToken));
        Assert.Equal(HttpStatusCode.Conflict, revokedNewRefreshResponse.StatusCode);

        // 8. Re-login and Logout
        client.DefaultRequestHeaders.Authorization = null;
        var reloginResponse = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(email, password));
        Assert.Equal(HttpStatusCode.OK, reloginResponse.StatusCode);
        var reloginResult = await reloginResponse.Content.ReadFromJsonAsync<ApiResponse<AuthTokenResponse>>();
        Assert.NotNull(reloginResult?.Data);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", reloginResult.Data.AccessToken);
        var logoutResponse = await client.PostAsJsonAsync("/api/auth/logout", new LogoutRequest(reloginResult.Data.RefreshToken));
        Assert.Equal(HttpStatusCode.OK, logoutResponse.StatusCode);
    }

    [Fact]
    public async Task QA01_RegisterAndLogin_PasswordExceedingMaxLength_RejectedEarly()
    {
        _dbFixture.AssertAvailable();

        using var factory = new CustomWebApplicationFactory(_dbFixture);
        var client = factory.CreateClient();

        var overlongPassword = new string('P', 129);
        var registerResponse = await client.PostAsJsonAsync("/api/auth/register", new RegisterRequest(
            $"qa01_maxlen_{Guid.NewGuid():N}@example.com",
            $"max_{Guid.NewGuid():N}"[..16],
            overlongPassword,
            "Max Len User"));

        Assert.Equal(HttpStatusCode.BadRequest, registerResponse.StatusCode);
        var registerResult = await registerResponse.Content.ReadFromJsonAsync<ApiResponse<EmailVerificationDispatchResponse>>();
        Assert.Equal(ErrorCodes.ValidationMaxLength, registerResult?.Errors.FirstOrDefault()?.Code);

        var loginResponse = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(
            "nonexistent@example.com",
            overlongPassword));

        Assert.Equal(HttpStatusCode.Unauthorized, loginResponse.StatusCode);
        var loginResult = await loginResponse.Content.ReadFromJsonAsync<ApiResponse<AuthTokenResponse>>();
        Assert.Equal(ErrorCodes.AuthInvalidCredentials, loginResult?.Errors.FirstOrDefault()?.Code);
    }
}
