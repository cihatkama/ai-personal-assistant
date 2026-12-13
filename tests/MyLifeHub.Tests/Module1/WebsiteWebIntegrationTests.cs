using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace MyLifeHub.Tests.Module1;

/// <summary>
/// WebApplicationFactory ile HTTP entegrasyon testleri: NFR-GUV-01 (kimlik doğrulama),
/// K5 (hız sınırı & soru uzunluğu), M4 (Cache-Control: no-store).
/// </summary>
public sealed class WebsiteWebIntegrationTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> _factory;

    public WebsiteWebIntegrationTests(WebApplicationFactory<Program> factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task NFR_GUV_01_UnauthenticatedUser_CannotAccessWebsiteStudio()
    {
        using var client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });

        var response = await client.GetAsync("/Website");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("/Account/Login", response.Headers.Location?.ToString());
    }

    [Fact]
    public async Task NFR_GUV_01_UnauthenticatedUser_CannotPostPublish()
    {
        using var client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });

        var response = await client.PostAsync("/Website/Publish", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["explicitApproval"] = "true"
        }));

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("/Account/Login", response.Headers.Location?.ToString());
    }

    [Fact]
    public async Task M4_UnpublishedPublicProfile_Returns404WithNoStoreHeader()
    {
        using var client = _factory.CreateClient();

        var response = await client.GetAsync("/p/olmayan-profil-xyz");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore == true);
    }

    [Fact]
    public async Task K5_VisitorAiEndpoint_EnforcesMaxLengthAndRateLimit()
    {
        using var client = _factory.CreateClient();

        // 500 karakterden uzun soru -> HTTP 400
        var tooLong = new string('a', 501);
        var badRes = await client.PostAsJsonAsync("/api/public/site/cihat-kama/ask", new { question = tooLong });
        Assert.Equal(HttpStatusCode.BadRequest, badRes.StatusCode);

        // Dakikada 5 istek limiti: ardışık isteklerde 429 TooManyRequests dönmeli
        HttpStatusCode lastStatus = HttpStatusCode.OK;
        for (var i = 0; i < 6; i++)
        {
            var res = await client.PostAsJsonAsync("/api/public/site/cihat-kama/ask", new { question = "Merhaba" });
            lastStatus = res.StatusCode;
            if (lastStatus == HttpStatusCode.TooManyRequests) break;
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, lastStatus);
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/Finance")]
    [InlineData("/Social")]
    [InlineData("/Calendar")]
    [InlineData("/Knowledge")]
    [InlineData("/Knowledge/DownloadAttachment?id=00000000-0000-0000-0000-000000000001")]
    public async Task NFR_GUV_01_And_KT_06_UnauthenticatedUser_CannotAccessPrivateModulesOrAttachments(string path)
    {
        using var client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });

        var response = await client.GetAsync(path);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("/Account/Login", response.Headers.Location?.ToString());
    }
}
