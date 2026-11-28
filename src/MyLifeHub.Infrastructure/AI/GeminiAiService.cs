using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MyLifeHub.Application.Common.Interfaces;
using MyLifeHub.Application.Common.Options;

namespace MyLifeHub.Infrastructure.AI;

public sealed class GeminiAiService : IAiAssistantService
{
    private static readonly SemaphoreSlim DiscoveryGate = new(1, 1);
    private static List<string>? _cachedDiscoveredModels;
    private static DateTimeOffset _cachedDiscoveredAtUtc = DateTimeOffset.MinValue;

    private static readonly HashSet<string> UnmaskedPublicEmailKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "GenelEposta"
    };

    private readonly HttpClient _httpClient;
    private readonly GeminiOptions _options;
    private readonly UserProfileOptions _userProfile;
    private readonly IAiPrivacyFilter _privacyFilter;
    private readonly ILogger<GeminiAiService> _logger;

    public GeminiAiService(
        HttpClient httpClient,
        IOptions<GeminiOptions> options,
        IOptions<UserProfileOptions> userProfile,
        IAiPrivacyFilter privacyFilter,
        ILogger<GeminiAiService> logger)
    {
        _httpClient = httpClient;
        _options = options.Value;
        _userProfile = userProfile.Value;
        _privacyFilter = privacyFilter;
        _logger = logger;
    }

    public bool IsConfigured => !string.IsNullOrWhiteSpace(_options.ApiKey);

    public async Task<AiPromptResponse> AskAsync(AiPromptRequest request, CancellationToken cancellationToken = default)
    {
        if (!IsConfigured)
        {
            return new AiPromptResponse(
                IsSuccess: false,
                Content: string.Empty,
                ErrorMessage: "Google Gemini API anahtarı henüz tanımlanmamış. Terminalde `dotnet user-secrets set \"Gemini:ApiKey\" \"<API_KEY>\" --project src/MyLifeHub.Web/MyLifeHub.Web.csproj` komutuyla ekleyebilirsiniz.");
        }

        var promptBuilder = new StringBuilder();
        promptBuilder.AppendLine(_privacyFilter.SanitizeText(request.UserPrompt));

        // NFR-GIZ-01: FilterAllowedFields ile bloklu anahtarları ele ve izinli alanları maskele (onaylı GenelEposta hariç)
        if (request.AllowedContextFields is { Count: > 0 })
        {
            var allowedKeys = new HashSet<string>(request.AllowedContextFields.Keys, StringComparer.OrdinalIgnoreCase);
            var filtered = _privacyFilter.FilterAllowedFields(request.AllowedContextFields, allowedKeys, UnmaskedPublicEmailKeys);

            if (filtered.Count > 0)
            {
                promptBuilder.AppendLine();
                promptBuilder.AppendLine("İzin verilen bağlam:");
                foreach (var (key, value) in filtered)
                {
                    promptBuilder.AppendLine($"- {key}: {value}");
                }
            }
        }

        var userFullName = _userProfile.GetDisplayFullName();
        var systemInstruction = string.IsNullOrWhiteSpace(request.SystemInstruction)
            ? $"Sen {userFullName} için çalışan MyLife HUB kişisel yaşam asistanısın. Yanıtlarını Türkçe, kısa, net ve yapıcı ver."
            : request.SystemInstruction;

        var payload = new
        {
            system_instruction = new
            {
                parts = new[] { new { text = systemInstruction } }
            },
            contents = new[]
            {
                new
                {
                    role = "user",
                    parts = new[] { new { text = promptBuilder.ToString() } }
                }
            }
        };

        var totalBudgetSeconds = Math.Clamp(_options.TotalBudgetSeconds, 10, 60);
        using var budgetCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        budgetCts.CancelAfter(TimeSpan.FromSeconds(totalBudgetSeconds));

        var candidateModels = BuildInitialCandidateModels();
        var triedModels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // 1) Birincil + yapılandırılmış yedek modelleri toplam süre bütçesi içinde dene
        var firstPass = await TryModelsAsync(candidateModels, triedModels, payload, budgetCts.Token, cancellationToken);
        if (firstPass.SuccessResponse is not null)
        {
            return firstPass.SuccessResponse;
        }

        var lastStatusCode = firstPass.LastStatusCode;
        var hadTimeout = firstPass.HadTimeout;

        // 2) Süre bütçesi kaldıysa API anahtarının erişebildiği modelleri otomatik keşfet
        if (!budgetCts.IsCancellationRequested && lastStatusCode is not (HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden))
        {
            var discoveredModels = await DiscoverAvailableFlashModelsAsync(budgetCts.Token);
            var remaining = discoveredModels.Where(m => !triedModels.Contains(m)).Take(2).ToList();

            if (remaining.Count > 0)
            {
                _logger.LogInformation("Yedek keşif modelleri deneniyor: {Models}", string.Join(", ", remaining));
                var secondPass = await TryModelsAsync(remaining, triedModels, payload, budgetCts.Token, cancellationToken);
                if (secondPass.SuccessResponse is not null)
                {
                    return secondPass.SuccessResponse;
                }

                lastStatusCode ??= secondPass.LastStatusCode;
                hadTimeout |= secondPass.HadTimeout;
            }
        }

        var friendlyMessage = lastStatusCode switch
        {
            HttpStatusCode.ServiceUnavailable =>
                "Google Gemini sunucuları şu anda yoğun (HTTP 503). Yedek modeller de yanıt veremedi; lütfen kısa süre sonra tekrar deneyin.",
            HttpStatusCode.TooManyRequests =>
                "Google Gemini istek kotası geçici olarak doldu (HTTP 429). Lütfen kısa bir süre sonra tekrar deneyin.",
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden =>
                "Google Gemini API anahtarı geçersiz veya yetkisiz (HTTP 401/403). Lütfen API anahtarınızı kontrol edin.",
            _ when hadTimeout || budgetCts.IsCancellationRequested =>
                "Google Gemini sunucuları belirlenen süre içinde yanıt vermedi. Temel panel işlemleri çalışmaya devam ediyor; lütfen tekrar deneyin.",
            _ =>
                "Yapay zekâ servisine şu anda ulaşılamıyor. Form ve filtre işlemlerini normal şekilde kullanmaya devam edebilirsiniz."
        };

        return new AiPromptResponse(
            IsSuccess: false,
            Content: string.Empty,
            ErrorMessage: friendlyMessage);
    }

    private List<string> BuildInitialCandidateModels()
    {
        var list = new List<string>();
        if (!string.IsNullOrWhiteSpace(_options.Model))
        {
            list.Add(_options.Model.Trim());
        }

        if (_options.FallbackModels is { Count: > 0 })
        {
            foreach (var fallback in _options.FallbackModels)
            {
                if (!string.IsNullOrWhiteSpace(fallback) &&
                    !list.Contains(fallback.Trim(), StringComparer.OrdinalIgnoreCase))
                {
                    list.Add(fallback.Trim());
                }
            }
        }

        return list;
    }

    private async Task<(AiPromptResponse? SuccessResponse, HttpStatusCode? LastStatusCode, bool HadTimeout)> TryModelsAsync(
        IEnumerable<string> models,
        HashSet<string> triedModels,
        object payload,
        CancellationToken budgetToken,
        CancellationToken callerToken)
    {
        HttpStatusCode? lastStatus = null;
        var hadTimeout = false;
        var perAttemptSeconds = Math.Clamp(_options.PerAttemptTimeoutSeconds, 4, 30);

        foreach (var model in models)
        {
            if (budgetToken.IsCancellationRequested)
            {
                hadTimeout = true;
                break;
            }

            if (!triedModels.Add(model))
            {
                continue;
            }

            // Güvenlik (Ö9): API anahtarını URL query string yerine x-goog-api-key HTTP başlığında gönder
            var endpoint = $"{_options.BaseUrl.TrimEnd('/')}/models/{model}:generateContent";

            using var attemptCts = CancellationTokenSource.CreateLinkedTokenSource(budgetToken);
            attemptCts.CancelAfter(TimeSpan.FromSeconds(perAttemptSeconds));

            try
            {
                using var httpRequest = new HttpRequestMessage(HttpMethod.Post, endpoint)
                {
                    Content = JsonContent.Create(payload)
                };
                httpRequest.Headers.Add("x-goog-api-key", _options.ApiKey);

                using var response = await _httpClient.SendAsync(httpRequest, attemptCts.Token);

                if (response.IsSuccessStatusCode)
                {
                    using var jsonDoc = await JsonDocument.ParseAsync(
                        await response.Content.ReadAsStreamAsync(attemptCts.Token),
                        cancellationToken: attemptCts.Token);

                    var text = jsonDoc.RootElement
                        .GetProperty("candidates")[0]
                        .GetProperty("content")
                        .GetProperty("parts")[0]
                        .GetProperty("text")
                        .GetString();

                    return (new AiPromptResponse(
                        IsSuccess: true,
                        Content: text ?? string.Empty,
                        ModelUsed: model), response.StatusCode, hadTimeout);
                }

                lastStatus = response.StatusCode;
                var errorBody = await response.Content.ReadAsStringAsync(callerToken);
                _logger.LogWarning(
                    "Gemini modeli ({Model}) başarısız oldu. Durum: {StatusCode}, Detay: {Body}",
                    model,
                    response.StatusCode,
                    errorBody);

                if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                {
                    return (null, response.StatusCode, hadTimeout);
                }
            }
            catch (OperationCanceledException) when (!callerToken.IsCancellationRequested)
            {
                hadTimeout = true;
                _logger.LogWarning(
                    "Gemini modeli ({Model}) {Seconds} saniyede yanıt vermedi; sıradaki yedek modele geçiliyor.",
                    model,
                    perAttemptSeconds);
            }
            catch (Exception ex) when (ex is HttpRequestException or JsonException or KeyNotFoundException)
            {
                _logger.LogWarning(ex, "Gemini modeli ({Model}) çağrılırken hata oluştu; sıradaki modele geçiliyor.", model);
            }
        }

        return (null, lastStatus, hadTimeout);
    }

    private async Task<List<string>> DiscoverAvailableFlashModelsAsync(CancellationToken cancellationToken)
    {
        if (_cachedDiscoveredModels is not null && DateTimeOffset.UtcNow - _cachedDiscoveredAtUtc < TimeSpan.FromMinutes(10))
        {
            return _cachedDiscoveredModels;
        }

        await DiscoveryGate.WaitAsync(cancellationToken);
        try
        {
            if (_cachedDiscoveredModels is not null && DateTimeOffset.UtcNow - _cachedDiscoveredAtUtc < TimeSpan.FromMinutes(10))
            {
                return _cachedDiscoveredModels;
            }

            var endpoint = $"{_options.BaseUrl.TrimEnd('/')}/models";
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(TimeSpan.FromSeconds(5));

            using var httpRequest = new HttpRequestMessage(HttpMethod.Get, endpoint);
            httpRequest.Headers.Add("x-goog-api-key", _options.ApiKey);

            using var response = await _httpClient.SendAsync(httpRequest, cts.Token);
            if (!response.IsSuccessStatusCode)
            {
                return [];
            }

            using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cts.Token), cancellationToken: cts.Token);
            if (!doc.RootElement.TryGetProperty("models", out var modelsElement))
            {
                return [];
            }

            var found = new List<string>();
            foreach (var item in modelsElement.EnumerateArray())
            {
                if (!item.TryGetProperty("name", out var nameProp)) continue;
                var rawName = nameProp.GetString();
                if (string.IsNullOrWhiteSpace(rawName)) continue;

                var shortName = rawName.StartsWith("models/", StringComparison.OrdinalIgnoreCase)
                    ? rawName["models/".Length..]
                    : rawName;

                if (!shortName.Contains("gemini", StringComparison.OrdinalIgnoreCase) ||
                    !shortName.Contains("flash", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (item.TryGetProperty("supportedGenerationMethods", out var methods))
                {
                    var supportsGenerate = methods.EnumerateArray()
                        .Any(m => string.Equals(m.GetString(), "generateContent", StringComparison.OrdinalIgnoreCase));
                    if (!supportsGenerate) continue;
                }

                found.Add(shortName);
            }

            var ordered = found
                .OrderByDescending(m => m.Contains("lite", StringComparison.OrdinalIgnoreCase))
                .ThenByDescending(m => m, StringComparer.OrdinalIgnoreCase)
                .ToList();

            _cachedDiscoveredModels = ordered;
            _cachedDiscoveredAtUtc = DateTimeOffset.UtcNow;

            return ordered;
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Gemini model listesi keşfi başarısız oldu.");
            return [];
        }
        finally
        {
            DiscoveryGate.Release();
        }
    }
}
