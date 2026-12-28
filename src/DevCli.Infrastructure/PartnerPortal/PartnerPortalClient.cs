using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DevCli.Core;

namespace DevCli.Infrastructure.PartnerPortal;

/// <summary>
/// Pure-HTTP Partner Center SPA internal API client populated from verified HAR
/// captures (`d74603fefbf1`, `93b730767147` &amp; `033c0c39a14c`). Uses cookie/token
/// session headers injected by <see cref="PartnerAuthHttpHandler"/> and
/// <see cref="PartnerHttpResilience"/>. Mutations whose exact save/upload requests
/// have not been captured yet fail loudly with <c>partner-api-not-captured</c> so
/// callers can safely fall back via <c>--engine edge</c>.
/// </summary>
public sealed class PartnerPortalClient : IPartnerPortalClient
{
    public const string DefaultBaseUrl = "https://partner.microsoft.com";

    private const string XfusUploadBaseUrl = "https://upload.xboxlive.com/api/v2/assets";
    private const string XfusClientType = "js-xfusuploader";
    private const string XfusClientVersion = "2.4.9";
    private const int MaxUploadRounds = 10;

    private readonly HttpClient _http;
    private readonly string _baseUrl;
    private readonly PartnerBlobUploader _blobUploader;
    private readonly TimeSpan _packagePollInterval;
    private readonly TimeSpan _packagePollTimeout;

    public PartnerPortalClient(
        HttpClient http,
        string baseUrl = DefaultBaseUrl,
        TimeSpan? packagePollInterval = null,
        TimeSpan? packagePollTimeout = null)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentException.ThrowIfNullOrWhiteSpace(baseUrl);
        TimeSpan interval = packagePollInterval ?? TimeSpan.FromSeconds(2);
        TimeSpan timeout = packagePollTimeout ?? TimeSpan.FromMinutes(5);
        if (interval <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(packagePollInterval));
        }

        if (timeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(packagePollTimeout));
        }

        _http = http;
        _baseUrl = baseUrl.TrimEnd('/');
        _blobUploader = new PartnerBlobUploader(http);
        _packagePollInterval = interval;
        _packagePollTimeout = timeout;
    }

    public async Task<PartnerSubmissionOverview> GetSubmissionOverviewAsync(
        string storeId,
        string? submissionId = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(storeId);

        JsonElement selected;
        if (!string.IsNullOrWhiteSpace(submissionId))
        {
            selected = await GetJsonAsync(
                $"{_baseUrl}/en-us/dashboard/product/api/{Uri.EscapeDataString(storeId)}/submissions/{Uri.EscapeDataString(submissionId)}?expand=properties,workflowDetails,pagestate&isArchived=true&includeLinks=true",
                ct).ConfigureAwait(false);
        }
        else
        {
            JsonElement listDoc = await GetJsonAsync(
                $"{_baseUrl}/en-us/dashboard/product/api/{Uri.EscapeDataString(storeId)}/submissions?loadwitherrors=true",
                ct).ConfigureAwait(false);
            if (!TryGetArray(listDoc, "submissions", out JsonElement subs) || subs.GetArrayLength() == 0)
            {
                throw new DecoException($"No submissions found for product '{storeId}'.", "partner-api-drift");
            }

            selected = PickActiveSubmission(subs);
        }

        return ParseSubmissionOverview(storeId, selected);
    }

    public async Task<PartnerSubmissionOverview> CreateDraftSubmissionAsync(
        string storeId,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(storeId);

        JsonElement nav = await GetJsonAsync(
            $"{_baseUrl}/en-us/dashboard/product/api/products/{Uri.EscapeDataString(storeId)}/productAndFocusNav",
            ct).ConfigureAwait(false);

        string numericProductId = Str(Prop(nav, "product"), "id");
        if (string.IsNullOrWhiteSpace(numericProductId))
        {
            throw new DecoException($"Could not resolve numeric product ID for '{storeId}'.", "partner-api-drift");
        }

        JsonElement listDoc = await GetJsonAsync(
            $"{_baseUrl}/en-us/dashboard/product/api/{Uri.EscapeDataString(storeId)}/submissions?loadwitherrors=true",
            ct).ConfigureAwait(false);
        if (!TryGetArray(listDoc, "submissions", out JsonElement subs) || subs.GetArrayLength() == 0)
        {
            throw new DecoException($"No base submission found to clone for '{storeId}'.", "partner-api-drift");
        }

        JsonElement? existingDraft = FindSubmissionByType(subs, "InProgress");
        if (existingDraft is JsonElement draft)
        {
            return ParseSubmissionOverview(storeId, draft);
        }

        JsonElement? published = FindSubmissionByType(subs, "Published");
        string baseSubId = published is JsonElement pub
            ? Str(pub, "id")
            : Str(subs[0], "id");
        if (string.IsNullOrWhiteSpace(baseSubId))
        {
            throw new DecoException($"Could not resolve base submission ID for '{storeId}'.", "partner-api-drift");
        }

        JsonElement created = await PostJsonAsync(
            $"{_baseUrl}/en-us/dashboard/product/api/{Uri.EscapeDataString(numericProductId)}/submissions/{Uri.EscapeDataString(baseSubId)}/invoke?linkRel=update",
            jsonBody: null,
            ct).ConfigureAwait(false);

        return ParseSubmissionOverview(storeId, created);
    }

    public async Task<PartnerPublishMode> GetPublishOptionsAsync(
        string storeId,
        string submissionId,
        CancellationToken ct = default)
    {
        PartnerSubmissionOverview overview = await GetSubmissionOverviewAsync(storeId, submissionId, ct).ConfigureAwait(false);
        return overview.PublishMode ?? PartnerPublishMode.Manual;
    }

    public async Task SetPublishOptionsAsync(
        string storeId,
        string submissionId,
        PartnerPublishMode mode,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(storeId);
        ArgumentException.ThrowIfNullOrWhiteSpace(submissionId);

        string detailUrl = $"{_baseUrl}/en-us/dashboard/product/api/{Uri.EscapeDataString(storeId)}/submissions/{Uri.EscapeDataString(submissionId)}?expand=properties,workflowDetails,pagestate&isArchived=true&includeLinks=true";
        JsonElement detail = await GetJsonAsync(detailUrl, ct).ConfigureAwait(false);
        JsonElement props = Prop(detail, "submissionProperties");
        if (props.ValueKind != JsonValueKind.Object)
        {
            throw new DecoException(
                $"submissionProperties missing on '{storeId}/{submissionId}'.",
                "partner-api-drift");
        }

        JsonObject? body = JsonNode.Parse(props.GetRawText()) as JsonObject;
        if (body is null)
        {
            throw new DecoException(
                $"submissionProperties on '{storeId}/{submissionId}' is not a JSON object.",
                "partner-api-drift");
        }

        bool manual = mode == PartnerPublishMode.Manual;
        body["isManualPublish"] = manual;
        body["pageState"] = "Updated";

        string saveUrl = $"{_baseUrl}/en-us/dashboard/product/api/{Uri.EscapeDataString(storeId)}/submissions/{Uri.EscapeDataString(submissionId)}/properties";
        JsonElement saved = await PutJsonAsync(saveUrl, body.ToJsonString(), ct).ConfigureAwait(false);
        JsonElement savedFlag = Prop(saved, "isManualPublish");
        if (savedFlag.ValueKind is not (JsonValueKind.True or JsonValueKind.False)
            || savedFlag.GetBoolean() != manual)
        {
            throw new DecoException(
                $"Partner Center did not persist isManualPublish={manual} for '{storeId}/{submissionId}'.",
                "partner-api-drift");
        }
    }

    public Task SubmitDraftAsync(string storeId, string submissionId, CancellationToken ct = default) =>
        throw NotCaptured("SubmitDraft");

    public async Task<PartnerValidationReport> ValidateSubmissionAsync(
        string storeId,
        string submissionId,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(storeId);
        ArgumentException.ThrowIfNullOrWhiteSpace(submissionId);

        string basePath = $"{_baseUrl}/en-us/dashboard/product/api/{Uri.EscapeDataString(storeId)}/submissions/{Uri.EscapeDataString(submissionId)}/validate";
        JsonElement doc = await PostJsonAsync(basePath, jsonBody: null, ct).ConfigureAwait(false);
        PartnerValidationReport report = ParseValidationReport(submissionId, doc);

        DateTimeOffset deadline = DateTimeOffset.UtcNow.AddSeconds(120);
        while (!report.IsComplete && DateTimeOffset.UtcNow < deadline)
        {
            string token = Str(Prop(doc, "pendingUpdate"), "token");
            if (string.IsNullOrWhiteSpace(token))
            {
                token = Str(doc, "id");
            }

            if (string.IsNullOrWhiteSpace(token))
            {
                break;
            }

            doc = await GetJsonAsync($"{basePath}?token={Uri.EscapeDataString(token)}", ct).ConfigureAwait(false);
            report = ParseValidationReport(submissionId, doc);
            if (!report.IsComplete)
            {
                await Task.Delay(TimeSpan.FromSeconds(1), ct).ConfigureAwait(false);
            }
        }

        return report;
    }

    public Task<PartnerPriceTierCatalog> GetPriceTierCatalogAsync(string storeId, string submissionId, CancellationToken ct = default) =>
        throw NotCaptured("GetPriceTierCatalog");

    public async Task<PartnerPricingDraft> GetPricingAsync(
        string storeId,
        string submissionId,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(storeId);
        ArgumentException.ThrowIfNullOrWhiteSpace(submissionId);

        JsonElement root = await GetJsonAsync(
            $"{_baseUrl}/en-us/dashboard/availability/api/product/{Uri.EscapeDataString(storeId)}/submissions/{Uri.EscapeDataString(submissionId)}?version=2",
            ct).ConfigureAwait(false);

        JsonElement pricingV3 = Prop(root, "PricingV3");
        if (pricingV3.ValueKind != JsonValueKind.Object)
        {
            throw new DecoException($"PricingV3 missing on availability response for '{storeId}/{submissionId}'.", "partner-api-drift");
        }

        var currencyByMarket = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (TryGetArray(Prop(root, "DomainData"), "Markets", out JsonElement markets))
        {
            foreach (JsonElement market in markets.EnumerateArray())
            {
                string code = Str(market, "Code");
                string curr = Str(market, "CurrencyCode");
                if (!string.IsNullOrWhiteSpace(code) && !string.IsNullOrWhiteSpace(curr))
                {
                    currencyByMarket[code] = curr;
                }
            }
        }

        string baseTierId = string.Empty;
        string currencyCode = string.Empty;
        decimal? baseAmount = null;
        var overrides = new List<PartnerMarketOverride>();

        if (TryGetArray(pricingV3, "PriceGroups", out JsonElement groups))
        {
            foreach (JsonElement group in groups.EnumerateArray())
            {
                bool isDefault = Bool(group, "IsDefault");
                string marketCode = Str(group, "MarketOfSelection");
                if (!TryGetArray(group, "Schedules", out JsonElement schedules) || schedules.GetArrayLength() == 0)
                {
                    continue;
                }

                JsonElement firstSched = schedules[0];
                string tierId = Str(firstSched, "RevisionTierId");
                decimal? retailPrice = TryDecimal(firstSched, "RetailPrice");

                if (isDefault)
                {
                    baseTierId = tierId;
                    baseAmount = retailPrice;
                    if (!string.IsNullOrWhiteSpace(marketCode) && currencyByMarket.TryGetValue(marketCode, out string? resolvedCurr))
                    {
                        currencyCode = resolvedCurr;
                    }
                    else if (!string.IsNullOrWhiteSpace(marketCode))
                    {
                        currencyCode = marketCode;
                    }
                }
                else if (!string.IsNullOrWhiteSpace(marketCode) && !string.IsNullOrWhiteSpace(tierId))
                {
                    overrides.Add(new PartnerMarketOverride(marketCode, tierId));
                }
            }
        }

        return new PartnerPricingDraft(
            baseTierId,
            currencyCode,
            baseAmount,
            IsAdvancedModel: Bool(root, "IsAdvancedFeatureEnabled") || overrides.Count > 0,
            overrides);
    }

    public Task<PartnerPricingDraft> SetPricingDraftAsync(string storeId, string submissionId, PartnerPricingDraft draft, CancellationToken ct = default) =>
        throw NotCaptured("SetPricingDraft");

    public async Task<IReadOnlyDictionary<string, PartnerLocaleListingPatch>> GetListingsAsync(
        string storeId,
        string submissionId,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(storeId);
        ArgumentException.ThrowIfNullOrWhiteSpace(submissionId);

        Dictionary<string, int> languageMap = await GetSelectedLanguageIdsAsync(storeId, submissionId, ct).ConfigureAwait(false);
        var result = new Dictionary<string, PartnerLocaleListingPatch>(StringComparer.OrdinalIgnoreCase);

        foreach ((string localeCode, int languageId) in languageMap)
        {
            JsonElement root = await GetListingJsonAsync(storeId, submissionId, languageId, ct).ConfigureAwait(false);
            PartnerLocaleListingPatch? patch = ParseListingPatch(localeCode, root);
            if (patch is not null)
            {
                result[localeCode] = patch;
            }
        }

        return result;
    }

    public Task UpdateLocaleListingAsync(string storeId, string submissionId, PartnerLocaleListingPatch patch, CancellationToken ct = default) =>
        throw NotCaptured("UpdateLocaleListing");

    public async Task<IReadOnlyList<PartnerRemoteAsset>> GetScreenshotsAsync(
        string storeId,
        string submissionId,
        string locale,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(storeId);
        ArgumentException.ThrowIfNullOrWhiteSpace(submissionId);
        ArgumentException.ThrowIfNullOrWhiteSpace(locale);

        Dictionary<string, int> languageMap = await GetSelectedLanguageIdsAsync(storeId, submissionId, ct).ConfigureAwait(false);
        if (!languageMap.TryGetValue(locale, out int languageId))
        {
            return [];
        }

        JsonElement root = await GetListingJsonAsync(storeId, submissionId, languageId, ct).ConfigureAwait(false);
        if (!TryGetArray(root, "listingModels", out JsonElement models) || models.GetArrayLength() == 0)
        {
            return [];
        }

        JsonElement first = models[0];
        // `listingAssets` is the canonical flat asset list; `windowsScreenshots` mirrors it
        // for legacy platform-specific consumers and may be absent on trimmed responses.
        JsonElement assets = TryGetArray(first, "listingAssets", out JsonElement listingAssets) && listingAssets.GetArrayLength() > 0
            ? listingAssets
            : Prop(first, "windowsScreenshots");
        if (assets.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var list = new List<PartnerRemoteAsset>();
        foreach (JsonElement item in assets.EnumerateArray())
        {
            if (Int(item, "assetType") != 10)
            {
                continue;
            }

            list.Add(new PartnerRemoteAsset(
                Str(item, "id"),
                Str(item, "fileName"),
                SizeBytes: 0,
                ContentHash: null,
                OrderIndex: Int(item, "displayOrder")));
        }

        return list.OrderBy(a => a.OrderIndex).ToList();
    }

    public Task<PartnerRemoteAsset> UploadScreenshotAsync(string storeId, string submissionId, string locale, string filePath, int orderIndex, CancellationToken ct = default) =>
        throw NotCaptured("UploadScreenshot");

    public Task ReorderScreenshotsAsync(string storeId, string submissionId, string locale, IReadOnlyList<string> orderedAssetIds, CancellationToken ct = default) =>
        throw NotCaptured("ReorderScreenshots");

    public Task DeleteScreenshotAsync(string storeId, string submissionId, string locale, string assetId, CancellationToken ct = default) =>
        throw NotCaptured("DeleteScreenshot");

    public async Task<IReadOnlyList<PartnerPackageStatus>> GetPackageStatusAsync(
        string storeId,
        string submissionId,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(storeId);
        ArgumentException.ThrowIfNullOrWhiteSpace(submissionId);

        JsonElement root = await GetJsonAsync(
            $"{_baseUrl}/dashboard/product/packages/api/v2.0/packagesets?productId={Uri.EscapeDataString(storeId)}&submissionId={Uri.EscapeDataString(submissionId)}&select=Validations",
            ct,
            extraHeaders: static req => req.Headers.TryAddWithoutValidation("ms-contract-version", "1.0"))
            .ConfigureAwait(false);

        if (root.ValueKind != JsonValueKind.Array || root.GetArrayLength() == 0)
        {
            return [];
        }

        var list = new List<PartnerPackageStatus>();
        foreach (JsonElement pkgSet in root.EnumerateArray())
        {
            if (!TryGetArray(pkgSet, "Packages", out JsonElement packages))
            {
                continue;
            }

            foreach (JsonElement pkg in packages.EnumerateArray())
            {
                var errors = new List<string>();
                if (TryGetArray(pkg, "ValidationItems", out JsonElement items))
                {
                    foreach (JsonElement item in items.EnumerateArray())
                    {
                        string msg = Str(item, "Message", "Description");
                        if (!string.IsNullOrWhiteSpace(msg))
                        {
                            errors.Add(msg);
                        }
                    }
                }

                list.Add(new PartnerPackageStatus(
                    Str(pkg, "Id"),
                    Str(pkg, "FileName"),
                    Str(pkg, "ProcessingState"),
                    errors));
            }
        }

        return list;
    }

    public Task DeleteStalePackageAsync(string storeId, string submissionId, string packageId, CancellationToken ct = default) =>
        throw NotCaptured("DeleteStalePackage");

    public async Task UploadPackageAsync(
        string storeId,
        string submissionId,
        string msixUploadPath,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(storeId);
        ArgumentException.ThrowIfNullOrWhiteSpace(submissionId);
        ArgumentException.ThrowIfNullOrWhiteSpace(msixUploadPath);
        if (!File.Exists(msixUploadPath))
        {
            throw new DecoException($"Upload file not found: {msixUploadPath}", "store-upload-failed");
        }

        string fileName = Path.GetFileName(msixUploadPath);
        long fileSize = new FileInfo(msixUploadPath).Length;

        string createUrl = $"{_baseUrl}/dashboard/product/packages/api/v2.0/packages?packageSetId=PS-{Uri.EscapeDataString(submissionId)}&storage=xfus";
        JsonElement created = await PostJsonAsync(
            createUrl,
            JsonSerializer.Serialize(new Dictionary<string, object?>
            {
                ["FileName"] = fileName,
                ["MarketGroupId"] = null,
            }),
            ct,
            extraHeaders: static req => req.Headers.TryAddWithoutValidation("ms-contract-version", "1.0"))
            .ConfigureAwait(false);

        string packageId = Str(created, "Id");
        string xfusId = Str(Prop(created, "UploadInfo"), "XfusId");
        if (string.IsNullOrWhiteSpace(packageId) || string.IsNullOrWhiteSpace(xfusId))
        {
            throw new DecoException(
                $"Package upload initialization missing Id/UploadInfo.XfusId for '{storeId}/{submissionId}'.",
                "partner-api-drift");
        }

        string uploadBase = $"{XfusUploadBaseUrl}/{Uri.EscapeDataString(xfusId)}";
        JsonElement uploadState = await PostXfusAsync(
            $"{uploadBase}/initialize",
            JsonSerializer.Serialize(new Dictionary<string, object?>
            {
                ["fileProperties"] = new Dictionary<string, object?>
                {
                    ["name"] = fileName,
                    ["size"] = fileSize,
                },
            }),
            ct,
            enableDeltaUploads: true).ConfigureAwait(false);

        bool uploadCompleted = false;
        for (int round = 0; round < MaxUploadRounds && !uploadCompleted; round++)
        {
            string sasUri = Str(Prop(uploadState, "directUploadParameters"), "sasUri");
            if (string.IsNullOrWhiteSpace(sasUri))
            {
                throw new DecoException(
                    "Package upload response is missing directUploadParameters.sasUri.",
                    "partner-api-drift");
            }

            if (TryGetArray(uploadState, "pendingBlocks", out JsonElement blocks))
            {
                foreach (JsonElement block in blocks.EnumerateArray())
                {
                    string blockId = Str(block, "blockIdBase64");
                    if (string.IsNullOrWhiteSpace(blockId))
                    {
                        throw new DecoException("Package upload block is missing blockIdBase64.", "partner-api-drift");
                    }

                    string blockUrl = $"{sasUri}{(sasUri.Contains('?') ? '&' : '?')}comp=block&blockid={Uri.EscapeDataString(blockId)}";
                    await _blobUploader.UploadBlockAsync(
                        blockUrl,
                        msixUploadPath,
                        Long(block, "offset"),
                        Long(block, "size"),
                        ct).ConfigureAwait(false);
                }
            }

            uploadState = await PostXfusAsync(
                $"{uploadBase}/continue",
                "\"\"",
                ct,
                configure: static req => req.Headers.TryAddWithoutValidation("UploadMethod", "2"))
                .ConfigureAwait(false);

            bool noPending = !TryGetArray(uploadState, "pendingBlocks", out JsonElement pending)
                || pending.GetArrayLength() == 0;
            uploadCompleted = noPending
                && (Int(uploadState, "status") == 2 || Long(uploadState, "uploadedBytes") >= fileSize);
        }

        if (!uploadCompleted)
        {
            throw new DecoException(
                $"Package upload for '{fileName}' did not complete after {MaxUploadRounds} continue round(s).",
                "store-upload-failed");
        }

        string commitUrl = $"{_baseUrl}/dashboard/product/packages/api/v2.0/packages/{Uri.EscapeDataString(packageId)}/commit";
        JsonElement committed = await PostJsonAsync(
            commitUrl,
            JsonSerializer.Serialize(new Dictionary<string, object?> { ["Id"] = packageId }),
            ct,
            extraHeaders: static req => req.Headers.TryAddWithoutValidation("ms-contract-version", "1.0"))
            .ConfigureAwait(false);

        await WaitForPackageProcessedAsync(packageId, committed, ct).ConfigureAwait(false);
    }

    private async Task<JsonElement> PostXfusAsync(
        string url,
        string jsonBody,
        CancellationToken ct,
        bool enableDeltaUploads = false,
        Action<HttpRequestMessage>? configure = null)
    {
        using HttpResponseMessage resp = await PartnerHttpResilience.SendWithRetryAsync(
            _http,
            () =>
            {
                var req = new HttpRequestMessage(HttpMethod.Post, url);
                req.Headers.TryAddWithoutValidation("Accept", "application/json, text/plain, */*");
                req.Headers.TryAddWithoutValidation("Tenant", "DCE");
                req.Headers.TryAddWithoutValidation("X-MS-ClientType", XfusClientType);
                req.Headers.TryAddWithoutValidation("X-MS-ClientVersion", XfusClientVersion);
                if (enableDeltaUploads)
                {
                    req.Headers.TryAddWithoutValidation("X-MS-EnableDeltaUploads", "true");
                }

                req.Headers.TryAddWithoutValidation("Origin", _baseUrl);
                req.Headers.TryAddWithoutValidation("Referer", _baseUrl + "/");
                configure?.Invoke(req);
                req.Content = new StringContent(jsonBody, Encoding.UTF8, "application/json");
                return req;
            },
            ct,
            authFailureReason: "store-upload-failed",
            authFailureExitCode: ExitCodes.Error).ConfigureAwait(false);

        return await ReadJsonAsync(resp, url, ct).ConfigureAwait(false);
    }

    private async Task WaitForPackageProcessedAsync(
        string packageId,
        JsonElement packageRecord,
        CancellationToken ct)
    {
        string url = $"{_baseUrl}/dashboard/product/packages/api/v2.0/packages/{Uri.EscapeDataString(packageId)}";
        DateTimeOffset deadline = DateTimeOffset.UtcNow + _packagePollTimeout;
        JsonElement current = packageRecord;
        while (true)
        {
            string state = Str(current, "ProcessingState");
            if (IsTerminalPackageState(state))
            {
                if (state.Contains("Fail", StringComparison.OrdinalIgnoreCase))
                {
                    string details = string.Join("; ", ValidationMessages(current));
                    throw new DecoException(
                        $"Package '{packageId}' processing ended as '{state}'"
                        + (details.Length > 0 ? $": {details}" : "."),
                        "store-upload-failed");
                }

                return;
            }

            if (DateTimeOffset.UtcNow >= deadline)
            {
                throw new DecoException(
                    $"Package '{packageId}' still '{state}' after {_packagePollTimeout.TotalMinutes:0.#} minute(s).",
                    "store-upload-failed");
            }

            await Task.Delay(_packagePollInterval, ct).ConfigureAwait(false);
            current = await GetJsonAsync(
                url,
                ct,
                extraHeaders: static req => req.Headers.TryAddWithoutValidation("ms-contract-version", "1.0"))
                .ConfigureAwait(false);
        }
    }

    private static bool IsTerminalPackageState(string state) =>
        !string.IsNullOrWhiteSpace(state)
        && !state.Equals("PendingUpload", StringComparison.OrdinalIgnoreCase)
        && !state.Equals("PendingCommit", StringComparison.OrdinalIgnoreCase)
        && !state.Equals("Uploaded", StringComparison.OrdinalIgnoreCase)
        && !state.Equals("InProcessing", StringComparison.OrdinalIgnoreCase);

    private static IEnumerable<string> ValidationMessages(JsonElement packageRecord)
    {
        if (!TryGetArray(packageRecord, "ValidationItems", out JsonElement items))
        {
            yield break;
        }

        foreach (JsonElement item in items.EnumerateArray())
        {
            string message = Str(item, "Message", "Description");
            if (!string.IsNullOrWhiteSpace(message))
            {
                yield return message;
            }
        }
    }

    private async Task<Dictionary<string, int>> GetSelectedLanguageIdsAsync(
        string storeId,
        string submissionId,
        CancellationToken ct)
    {
        JsonElement nav = await GetJsonAsync(
            $"{_baseUrl}/en-us/dashboard/product/api/products/{Uri.EscapeDataString(storeId)}/productAndFocusNav",
            ct).ConfigureAwait(false);
        string numericProductId = Str(Prop(nav, "product"), "id");
        if (string.IsNullOrWhiteSpace(numericProductId))
        {
            numericProductId = storeId;
        }

        JsonElement langRoot = await GetJsonAsync(
            $"{_baseUrl}/en-us/dashboard/product/api/products/{Uri.EscapeDataString(numericProductId)}/submissions/{Uri.EscapeDataString(submissionId)}/managelanguages?productType=Application",
            ct).ConfigureAwait(false);

        var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        if (TryGetArray(langRoot, "supportedLanguages", out JsonElement supported))
        {
            foreach (JsonElement lang in supported.EnumerateArray())
            {
                if (!Bool(lang, "selected"))
                {
                    continue;
                }

                string code = Str(lang, "code");
                int id = Int(lang, "id");
                if (!string.IsNullOrWhiteSpace(code) && id > 0)
                {
                    map[code] = id;
                }
            }
        }

        return map;
    }

    private Task<JsonElement> GetListingJsonAsync(
        string storeId,
        string submissionId,
        int languageId,
        CancellationToken ct) =>
        GetJsonAsync(
            $"{_baseUrl}/en-us/dashboard/product/api/nonjaguarlistings/products/{Uri.EscapeDataString(storeId)}/submissions/{Uri.EscapeDataString(submissionId)}/listings?languageId={languageId.ToString(CultureInfo.InvariantCulture)}",
            ct);

    private async Task<JsonElement> GetJsonAsync(
        string url,
        CancellationToken ct,
        Action<HttpRequestMessage>? extraHeaders = null)
    {
        using HttpResponseMessage resp = await PartnerHttpResilience.SendWithRetryAsync(
            _http,
            () =>
            {
                var req = new HttpRequestMessage(HttpMethod.Get, url);
                ApplyDefaultHeaders(req, url);
                extraHeaders?.Invoke(req);
                return req;
            },
            ct).ConfigureAwait(false);

        return await ReadJsonAsync(resp, url, ct).ConfigureAwait(false);
    }

    private async Task<JsonElement> PostJsonAsync(
        string url,
        string? jsonBody,
        CancellationToken ct,
        Action<HttpRequestMessage>? extraHeaders = null)
    {
        using HttpResponseMessage resp = await PartnerHttpResilience.SendWithRetryAsync(
            _http,
            () =>
            {
                var req = new HttpRequestMessage(HttpMethod.Post, url);
                ApplyDefaultHeaders(req, url);
                extraHeaders?.Invoke(req);
                req.Content = new StringContent(jsonBody ?? string.Empty, Encoding.UTF8, "application/json");
                return req;
            },
            ct).ConfigureAwait(false);

        return await ReadJsonAsync(resp, url, ct).ConfigureAwait(false);
    }

    private async Task<JsonElement> PutJsonAsync(
        string url,
        string jsonBody,
        CancellationToken ct,
        Action<HttpRequestMessage>? extraHeaders = null)
    {
        using HttpResponseMessage resp = await PartnerHttpResilience.SendWithRetryAsync(
            _http,
            () =>
            {
                var req = new HttpRequestMessage(HttpMethod.Put, url);
                ApplyDefaultHeaders(req, url);
                extraHeaders?.Invoke(req);
                req.Content = new StringContent(jsonBody, Encoding.UTF8, "application/json");
                return req;
            },
            ct).ConfigureAwait(false);

        return await ReadJsonAsync(resp, url, ct).ConfigureAwait(false);
    }

    private static void ApplyDefaultHeaders(HttpRequestMessage req, string url)
    {
        // Mirrors the captured SPA XHR headers that are stable across sessions
        // (cookies/bearer + request/trace ids are handled elsewhere).
        req.Headers.TryAddWithoutValidation("Accept", "application/json, text/plain, */*");
        if (url.Contains("/dashboard/product/api/", StringComparison.Ordinal))
        {
            req.Headers.TryAddWithoutValidation("x-product-type", "Application");
            req.Headers.TryAddWithoutValidation("x-product-features", string.Empty);
        }
    }

    private static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage resp, string url, CancellationToken ct)
    {
        string body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
        {
            string reason = resp.StatusCode is System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden
                ? "partner-auth-expired"
                : "partner-api-drift";
            throw new DecoException(
                $"Partner Center HTTP {(int)resp.StatusCode} from '{PartnerSecretRedactor.Redact(url)}': {PartnerHttpResilience.TruncateAndScrub(body)}",
                reason);
        }

        try
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(body) ? "{}" : body);
            return doc.RootElement.Clone();
        }
        catch (JsonException ex)
        {
            throw new DecoException(
                $"Partner Center returned non-JSON payload from '{PartnerSecretRedactor.Redact(url)}': {ex.Message}",
                "partner-api-drift");
        }
    }

    private static PartnerLocaleListingPatch? ParseListingPatch(string localeCode, JsonElement root)
    {
        if (!TryGetArray(root, "listingModels", out JsonElement models) || models.GetArrayLength() == 0)
        {
            return null;
        }

        JsonElement listing = Prop(models[0], "listing");
        if (listing.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var features = new List<string>();
        if (TryGetArray(listing, "features", out JsonElement featArr))
        {
            foreach (JsonElement f in featArr.EnumerateArray())
            {
                if (f.ValueKind == JsonValueKind.String)
                {
                    string val = f.GetString()?.Trim() ?? string.Empty;
                    if (!string.IsNullOrEmpty(val))
                    {
                        features.Add(val);
                    }
                }
            }
        }

        return new PartnerLocaleListingPatch(
            localeCode,
            Str(listing, "description"),
            Str(listing, "shortDescription"),
            Str(listing, "releaseNotes"),
            features,
            Str(listing, "devStudio"),
            Str(listing, "title"));
    }

    private static PartnerValidationReport ParseValidationReport(string submissionId, JsonElement doc)
    {
        JsonElement pending = Prop(doc, "pendingUpdate");
        string status = Str(pending, "status");
        if (string.IsNullOrWhiteSpace(status))
        {
            status = Str(doc, "status");
        }

        string failedReason = Str(pending, "failedReason");
        var items = new List<PartnerValidationItem>();
        if (TryGetArray(doc, "validations", out JsonElement validations))
        {
            foreach (JsonElement resource in validations.EnumerateArray())
            {
                string resourceName = Str(resource, "resource");
                if (!TryGetArray(resource, "validationItems", out JsonElement validationItems))
                {
                    continue;
                }

                foreach (JsonElement item in validationItems.EnumerateArray())
                {
                    string message = Str(item, "errorMessage");
                    if (string.IsNullOrWhiteSpace(message))
                    {
                        message = Str(item, "error");
                    }

                    items.Add(new PartnerValidationItem(
                        resourceName,
                        Str(item, "type"),
                        Int(item, "errorCode"),
                        message));
                }
            }
        }

        string parsedSubmissionId = Str(doc, "submissionId");
        return new PartnerValidationReport(
            string.IsNullOrWhiteSpace(parsedSubmissionId) ? submissionId : parsedSubmissionId,
            status,
            Bool(doc, "hasValidationErrors"),
            Bool(doc, "hasModuleFailures"),
            string.IsNullOrWhiteSpace(failedReason) ? null : failedReason,
            items);
    }

    private static JsonElement PickActiveSubmission(JsonElement subs) =>
        FindSubmissionByType(subs, "InProgress")
        ?? FindSubmissionByType(subs, "Published")
        ?? subs[0];

    private static JsonElement? FindSubmissionByType(JsonElement subs, string submissionType)
    {
        foreach (JsonElement sub in subs.EnumerateArray())
        {
            if (string.Equals(Str(sub, "submissionType"), submissionType, StringComparison.OrdinalIgnoreCase))
            {
                return sub;
            }
        }

        return null;
    }

    private static PartnerSubmissionOverview ParseSubmissionOverview(string storeId, JsonElement sub)
    {
        JsonElement props = Prop(sub, "submissionProperties");
        PartnerPublishMode? publishMode = null;
        if (props.ValueKind == JsonValueKind.Object && props.TryGetProperty("isManualPublish", out JsonElement mp))
        {
            publishMode = mp.ValueKind == JsonValueKind.True
                ? PartnerPublishMode.Manual
                : PartnerPublishMode.Immediate;
        }

        return new PartnerSubmissionOverview(
            storeId,
            Str(sub, "id"),
            Str(sub, "submissionType", "statusStringKey"),
            Str(sub, "workflowStatus", "statusStringKey"),
            publishMode,
            Bool(sub, "isEditable"));
    }

    private static DecoException NotCaptured(string operation) =>
        new(
            $"Partner Center '{operation}' endpoint awaits an authenticated HAR capture of its save request (see docs/HEADLESS-API-REVERSAL-TRACKER.md). Use `--engine edge` meanwhile.",
            "partner-api-not-captured");

    private static JsonElement Prop(JsonElement obj, string name) =>
        obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(name, out JsonElement val)
            ? val
            : default;

    private static bool TryGetArray(JsonElement obj, string name, out JsonElement array)
    {
        if (obj.ValueKind == JsonValueKind.Object
            && obj.TryGetProperty(name, out array)
            && array.ValueKind == JsonValueKind.Array)
        {
            return true;
        }

        array = default;
        return false;
    }

    private static string Str(JsonElement obj, params string[] names)
    {
        if (obj.ValueKind != JsonValueKind.Object)
        {
            return string.Empty;
        }

        foreach (string name in names)
        {
            if (obj.TryGetProperty(name, out JsonElement el) && el.ValueKind == JsonValueKind.String)
            {
                return el.GetString() ?? string.Empty;
            }
        }

        return string.Empty;
    }

    private static bool Bool(JsonElement obj, string name) =>
        obj.ValueKind == JsonValueKind.Object
        && obj.TryGetProperty(name, out JsonElement el)
        && el.ValueKind == JsonValueKind.True;

    private static int Int(JsonElement obj, string name) =>
        obj.ValueKind == JsonValueKind.Object
        && obj.TryGetProperty(name, out JsonElement el)
        && el.ValueKind == JsonValueKind.Number
        && el.TryGetInt32(out int v)
            ? v
            : 0;

    private static long Long(JsonElement obj, string name) =>
        obj.ValueKind == JsonValueKind.Object
        && obj.TryGetProperty(name, out JsonElement el)
        && el.ValueKind == JsonValueKind.Number
        && el.TryGetInt64(out long v)
            ? v
            : 0;

    private static decimal? TryDecimal(JsonElement obj, string name) =>
        obj.ValueKind == JsonValueKind.Object
        && obj.TryGetProperty(name, out JsonElement el)
        && el.ValueKind == JsonValueKind.Number
        && el.TryGetDecimal(out decimal v)
            ? v
            : null;
}
