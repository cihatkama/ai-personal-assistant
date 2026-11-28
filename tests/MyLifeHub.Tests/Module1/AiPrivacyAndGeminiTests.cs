using System.Net;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MyLifeHub.Application.Common.Interfaces;
using MyLifeHub.Application.Common.Options;
using MyLifeHub.Infrastructure.AI;
using Xunit;

namespace MyLifeHub.Tests.Module1;

/// <summary>
/// NFR-GIZ-01 (AiPrivacyFilter maskeleme & genel e-posta muafiyeti) ve GeminiAiService (x-goog-api-key + 503 fallback) testleri.
/// </summary>
public sealed class AiPrivacyAndGeminiTests
{
    [Fact]
    public void NFR_GIZ_01_PrivacyFilter_MasksPhoneTcknIbanAndKeepsApprovedPublicEmailUnmasked()
    {
        var filter = new AiPrivacyFilter();

        var source = new Dictionary<string, string>
        {
            ["Biyografi"] = "Tel: 0532 123 45 67, TCKN: 12345678901, IBAN: TR33 0006 1005 1978 6457 8413 26, gizli@mail.com",
            ["GenelEposta"] = "kamu.iletisim@kurum.org",
            ["PrivatePhone"] = "+90 532 000 00 00"
        };

        var allowed = new HashSet<string>(["Biyografi", "GenelEposta", "PrivatePhone"]);
        var unmasked = new HashSet<string>(["GenelEposta"]);

        var filtered = filter.FilterAllowedFields(source, allowed, unmasked);

        Assert.False(filtered.ContainsKey("PrivatePhone")); // bloklu anahtar elendi
        Assert.Contains("[MASKELENMİŞ-TELEFON]", filtered["Biyografi"]);
        Assert.Contains("[MASKELENMİŞ-TCKN]", filtered["Biyografi"]);
        Assert.Contains("[MASKELENMİŞ-IBAN]", filtered["Biyografi"]);
        Assert.Contains("[MASKELENMİŞ-EPOSTA]", filtered["Biyografi"]);
        Assert.Equal("kamu.iletisim@kurum.org", filtered["GenelEposta"]); // onaylı genel e-posta korundu (Ö2)
    }

    [Fact]
    public async Task GeminiAiService_SendsApiKeyInHeaderAndFallsBackOn503()
    {
        var handler = new SequenceHttpHandler(
            (HttpStatusCode.ServiceUnavailable, """{"error":{"code":503,"message":"overloaded"}}"""),
            (HttpStatusCode.OK, """{"candidates":[{"content":{"parts":[{"text":"Yedek modelden yanıt"}]}}]}"""));

        var httpClient = new HttpClient(handler);
        var geminiOptions = Options.Create(new GeminiOptions
        {
            ApiKey = "TEST_SECRET_KEY",
            Model = "gemini-3.8-flash",
            FallbackModels = ["gemini-2.5-flash-lite"],
            BaseUrl = "https://generativelanguage.googleapis.com/v1beta",
            PerAttemptTimeoutSeconds = 5,
            TotalBudgetSeconds = 15
        });
        var profileOptions = Options.Create(new UserProfileOptions { FirstName = "Cihat", LastName = "KAMA" });
        var service = new GeminiAiService(
            httpClient,
            geminiOptions,
            profileOptions,
            new AiPrivacyFilter(),
            NullLogger<GeminiAiService>.Instance);

        var result = await service.AskAsync(new AiPromptRequest("Merhaba"));

        Assert.True(result.IsSuccess);
        Assert.Equal("Yedek modelden yanıt", result.Content);
        Assert.Equal("gemini-2.5-flash-lite", result.ModelUsed);
        Assert.Equal(2, handler.CapturedRequests.Count);

        // Ö9: API anahtarı URL query string yerine x-goog-api-key başlığında gönderilmeli
        foreach (var req in handler.CapturedRequests)
        {
            Assert.DoesNotContain("key=", req.RequestUri!.ToString());
            Assert.True(req.Headers.TryGetValues("x-goog-api-key", out var values));
            Assert.Equal("TEST_SECRET_KEY", values.Single());
        }
    }

    private sealed class SequenceHttpHandler(params (HttpStatusCode Status, string Body)[] responses) : HttpMessageHandler
    {
        private int _index;
        public List<HttpRequestMessage> CapturedRequests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            CapturedRequests.Add(request);
            var current = _index < responses.Length ? responses[_index++] : responses[^1];
            var msg = new HttpResponseMessage(current.Status)
            {
                Content = new StringContent(current.Body, Encoding.UTF8, "application/json")
            };
            return Task.FromResult(msg);
        }
    }
}
