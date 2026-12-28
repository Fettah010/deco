using System.Net;
using System.Text;
using System.Text.Json;
using DevCli.Core;
using DevCli.Infrastructure.PartnerPortal;

namespace DevCli.Infrastructure.Tests;

public sealed class PartnerPortalClientTests
{
    private static string Fixture(string name)
    {
        string path = Path.Combine(
            AppContext.BaseDirectory,
            "..", "..", "..",
            "Fixtures", "PartnerCenter", name);
        return File.ReadAllText(Path.GetFullPath(path), Encoding.UTF8);
    }

    [Fact]
    public async Task GetSubmissionOverviewAndCreateDraft_ParsePartnerFixtures()
    {
        string navJson = Fixture("product-and-focus-nav.sample.json");
        string subsJson = Fixture("submissions-list.sample.json");
        string createdJson = Fixture("submission-draft-created.sample.json");

        using var handler = new RouteStubHandler(req =>
        {
            string pq = req.RequestUri!.PathAndQuery;
            if (pq.Contains("/productAndFocusNav", StringComparison.Ordinal))
            {
                return JsonOk(navJson);
            }

            if (pq.Contains("/submissions?loadwitherrors=true", StringComparison.Ordinal))
            {
                return JsonOk(subsJson);
            }

            if (req.Method == HttpMethod.Post && pq.Contains("/invoke?linkRel=update", StringComparison.Ordinal))
            {
                return JsonOk(createdJson);
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var http = new HttpClient(handler);
        var client = new PartnerPortalClient(http);

        PartnerSubmissionOverview current = await client.GetSubmissionOverviewAsync("9TESTSTOREAPP1");
        Assert.Equal("1152921505700000001", current.SubmissionId);
        Assert.Equal(PartnerPublishMode.Manual, current.PublishMode);
        Assert.Equal("Published", current.State);

        PartnerSubmissionOverview created = await client.CreateDraftSubmissionAsync("9TESTSTOREAPP1");
        Assert.Equal("1152921505700000002", created.SubmissionId);
        Assert.Equal("InProgress", created.State);
        Assert.True(created.IsDraftWritable);
    }

    [Fact]
    public async Task GetPricingAsync_ParsesPricingV3AndDomainMarkets()
    {
        string availJson = Fixture("availability-pricing.sample.json");
        using var handler = new RouteStubHandler(_ => JsonOk(availJson));
        using var http = new HttpClient(handler);
        var client = new PartnerPortalClient(http);

        PartnerPricingDraft pricing = await client.GetPricingAsync("9TESTSTOREAPP1", "1152921505700000002");

        Assert.Equal("DomainData|0", pricing.BaseTierId);
        Assert.Equal("EUR", pricing.CurrencyCode);
        Assert.Equal(0m, pricing.BaseAmount);
        Assert.False(pricing.IsAdvancedModel);
        Assert.Empty(pricing.MarketOverrides);
    }

    [Fact]
    public async Task GetSubmissionOverviewByExplicitId_SendsCapturedDetailUrlAndProductHeaders()
    {
        string detailJson = Fixture("submission-draft-created.sample.json");
        string? seenUrl = null;
        string? productType = null;
        string? accept = null;

        using var handler = new RouteStubHandler(req =>
        {
            seenUrl = req.RequestUri!.PathAndQuery;
            productType = req.Headers.TryGetValues("x-product-type", out var pt) ? pt.FirstOrDefault() : null;
            accept = req.Headers.Accept.ToString();
            return JsonOk(detailJson);
        });
        using var http = new HttpClient(handler);
        var client = new PartnerPortalClient(http);

        PartnerSubmissionOverview overview = await client.GetSubmissionOverviewAsync("9TESTSTOREAPP1", "1152921505700000002");

        Assert.NotNull(seenUrl);
        Assert.StartsWith("/en-us/dashboard/product/api/9TESTSTOREAPP1/submissions/1152921505700000002?", seenUrl);
        Assert.Contains("expand=properties,workflowDetails,pagestate", seenUrl);
        Assert.Equal("Application", productType);
        Assert.Equal("application/json, text/plain, */*", accept);
        Assert.Equal("1152921505700000002", overview.SubmissionId);
        Assert.Equal("InProgress", overview.State);
        Assert.Equal(PartnerPublishMode.Manual, overview.PublishMode);
        Assert.True(overview.IsDraftWritable);
    }

    [Fact]
    public async Task GetScreenshotsAsync_OrdersListingAssetsAndFallsBackToWindowsScreenshots()
    {
        string navJson = Fixture("product-and-focus-nav.sample.json");
        string langsJson = Fixture("manage-languages.sample.json");
        string withListingAssets = """
            {
              "listingModels": [{
                "listingAssets": [
                  { "id": "asset-2", "fileName": "02-second.png", "assetType": 10, "displayOrder": 1 },
                  { "id": "asset-ignored", "fileName": "logo.png", "assetType": 1, "displayOrder": 0 },
                  { "id": "asset-1", "fileName": "01-first.png", "assetType": 10, "displayOrder": 0 }
                ]
              }]
            }
            """;
        string withLegacyWindowsScreenshots = """
            {
              "listingModels": [{
                "windowsScreenshots": [
                  { "id": "asset-legacy", "fileName": "legacy.png", "assetType": 10, "displayOrder": 3 }
                ]
              }]
            }
            """;
        string currentListingJson = withListingAssets;

        using var handler = new RouteStubHandler(req =>
        {
            string pq = req.RequestUri!.PathAndQuery;
            if (pq.Contains("/productAndFocusNav", StringComparison.Ordinal))
            {
                return JsonOk(navJson);
            }

            if (pq.Contains("/managelanguages", StringComparison.Ordinal))
            {
                return JsonOk(langsJson);
            }

            if (pq.Contains("/listings?languageId=", StringComparison.Ordinal))
            {
                return JsonOk(currentListingJson);
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        using var http = new HttpClient(handler);
        var client = new PartnerPortalClient(http);

        IReadOnlyList<PartnerRemoteAsset> assets =
            await client.GetScreenshotsAsync("9TESTSTOREAPP1", "1152921505700000002", "en-us");
        Assert.Equal(new[] { "asset-1", "asset-2" }, assets.Select(a => a.AssetId).ToArray());
        Assert.Equal(new[] { "01-first.png", "02-second.png" }, assets.Select(a => a.FileName).ToArray());
        Assert.Equal(new[] { 0, 1 }, assets.Select(a => a.OrderIndex).ToArray());

        currentListingJson = withLegacyWindowsScreenshots;
        IReadOnlyList<PartnerRemoteAsset> legacy =
            await client.GetScreenshotsAsync("9TESTSTOREAPP1", "1152921505700000002", "en-us");
        PartnerRemoteAsset single = Assert.Single(legacy);
        Assert.Equal("asset-legacy", single.AssetId);
        Assert.Equal("legacy.png", single.FileName);
    }

    [Fact]
    public async Task GetListingsAndScreenshots_PreserveDevStudioFeaturesAndOrder()
    {
        string navJson = Fixture("product-and-focus-nav.sample.json");
        string langsJson = Fixture("manage-languages.sample.json");
        string listingJson = Fixture("listing-locale.sample.json");

        using var handler = new RouteStubHandler(req =>
        {
            string pq = req.RequestUri!.PathAndQuery;
            if (pq.Contains("/productAndFocusNav", StringComparison.Ordinal))
            {
                return JsonOk(navJson);
            }

            if (pq.Contains("/managelanguages", StringComparison.Ordinal))
            {
                return JsonOk(langsJson);
            }

            if (pq.Contains("/listings?languageId=", StringComparison.Ordinal))
            {
                return JsonOk(listingJson);
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var http = new HttpClient(handler);
        var client = new PartnerPortalClient(http);

        IReadOnlyDictionary<string, PartnerLocaleListingPatch> listings =
            await client.GetListingsAsync("9TESTSTOREAPP1", "1152921505700000002");

        Assert.Equal(3, listings.Count);
        Assert.True(listings.ContainsKey("en-us"));
        PartnerLocaleListingPatch en = listings["en-us"];
        Assert.Equal("SampleStudio", en.DevStudio);
        Assert.Equal("SampleApp", en.ProductName);
        Assert.Equal(15, en.Features.Count);

        IReadOnlyList<PartnerRemoteAsset> shots =
            await client.GetScreenshotsAsync("9TESTSTOREAPP1", "1152921505700000002", "en-us");
        Assert.Equal(2, shots.Count);
        Assert.Equal("01-home.png", shots[0].FileName);
        Assert.Equal("02-studio.png", shots[1].FileName);
    }

    [Fact]
    public async Task GetPackageStatusAsync_SendsContractHeaderAndParsesPackages()
    {
        string pkgsJson = Fixture("packagesets.sample.json");
        string? contractVersion = null;
        using var handler = new RouteStubHandler(req =>
        {
            contractVersion = req.Headers.TryGetValues("ms-contract-version", out var v) ? v.FirstOrDefault() : null;
            return JsonOk(pkgsJson);
        });
        using var http = new HttpClient(handler);
        var client = new PartnerPortalClient(http);

        IReadOnlyList<PartnerPackageStatus> pkgs =
            await client.GetPackageStatusAsync("9TESTSTOREAPP1", "1152921505700000002");

        Assert.Equal("1.0", contractVersion);
        PartnerPackageStatus pkg = Assert.Single(pkgs);
        Assert.Equal("SampleApp_1.1.0.0_multi.msixupload", pkg.FileName);
        Assert.Equal("Processed", pkg.State);
    }

    [Fact]
    public async Task ValidateSubmissionAsync_PostsThenPollsTokenUntilCompleted()
    {
        string runningJson = """
            {
              "submissionId": "1152921505700000002",
              "hasValidationErrors": false,
              "validations": [],
              "pendingUpdate": { "status": "Running", "token": "tok-1" }
            }
            """;
        string completedJson = Fixture("validate-report.sample.json");
        var calls = new List<string>();
        string? contentType = null;

        using var handler = new RouteStubHandler(req =>
        {
            calls.Add($"{req.Method} {req.RequestUri!.PathAndQuery}");
            if (req.Method == HttpMethod.Post)
            {
                contentType = req.Content?.Headers.ContentType?.MediaType;
            }

            if (req.Method == HttpMethod.Post)
            {
                return JsonOk(runningJson);
            }

            return req.RequestUri!.PathAndQuery.Contains("token=tok-1", StringComparison.Ordinal)
                ? JsonOk(completedJson)
                : new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        using var http = new HttpClient(handler);
        var client = new PartnerPortalClient(http);

        PartnerValidationReport report = await client.ValidateSubmissionAsync(
            "9TESTSTOREAPP1", "1152921505700000002");

        Assert.Equal(2, calls.Count);
        Assert.StartsWith("POST /en-us/dashboard/product/api/9TESTSTOREAPP1/submissions/1152921505700000002/validate", calls[0]);
        Assert.Equal("GET /en-us/dashboard/product/api/9TESTSTOREAPP1/submissions/1152921505700000002/validate?token=tok-1", calls[1]);
        Assert.Equal("application/json", contentType);
        Assert.True(report.IsComplete);
        Assert.Equal("Completed", report.Status);
        Assert.Equal("1152921505700000002", report.SubmissionId);
        Assert.False(report.HasValidationErrors);
        Assert.Equal(2, report.Items.Count);
        PartnerValidationItem error = Assert.Single(report.Errors);
        Assert.Equal("AgeRating", error.Resource);
        Assert.Equal(4021, error.ErrorCode);
        Assert.Equal("Screenshot filename must be unique", error.Message);
    }

    [Fact]
    public async Task Factory_WiresAuthCookiesAndResilienceIntoPortalClient()
    {
        string navJson = Fixture("product-and-focus-nav.sample.json");
        string subsJson = Fixture("submissions-list.sample.json");
        string createdJson = Fixture("submission-draft-created.sample.json");
        var provider = new StaticAuthProvider(new PartnerAuthSecretPayload(
            PartnerAuthMethod.SessionCookies,
            "morgan@example.com",
            string.Empty,
            null,
            null,
            null,
            new Dictionary<string, string> { ["session"] = "test-cookie" }));
        string? cookie = null;
        using var inner = new RouteStubHandler(req =>
        {
            cookie = req.Headers.TryGetValues("Cookie", out var vals) ? vals.FirstOrDefault() : null;
            string pq = req.RequestUri!.PathAndQuery;
            if (pq.Contains("/productAndFocusNav", StringComparison.Ordinal))
            {
                return JsonOk(navJson);
            }

            if (req.Method == HttpMethod.Post && pq.Contains("/invoke?linkRel=update", StringComparison.Ordinal))
            {
                return JsonOk(createdJson);
            }

            return pq.Contains("/submissions?loadwitherrors=true", StringComparison.Ordinal)
                ? JsonOk(subsJson)
                : new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        PartnerPortalClient client = PartnerPortalClientFactory.Create(provider, inner);
        PartnerSubmissionOverview created = await client.CreateDraftSubmissionAsync("9TESTSTOREAPP1");

        Assert.Equal("session=test-cookie", cookie);
        Assert.Equal("1152921505700000002", created.SubmissionId);
    }

    [Fact]
    public async Task RejectedSession_SurfacesPartnerAuthExpiredWithRemediation()
    {
        using var handler = new RouteStubHandler(_ => new HttpResponseMessage(HttpStatusCode.Unauthorized));
        using var http = new HttpClient(handler);
        var client = new PartnerPortalClient(http);

        var ex = await Assert.ThrowsAsync<DecoException>(
            () => client.GetSubmissionOverviewAsync("9TESTSTOREAPP1"));

        Assert.Equal("partner-auth-expired", ex.Reason);
        Assert.Equal(ExitCodes.UsageOrAuthNeeded, ex.ExitCode);
    }

    [Fact]
    public async Task SetPublishOptionsAsync_PutsUpdatedPropertiesWithCapturedShape()
    {
        string detailJson = Fixture("submission-draft-created.sample.json");
        string savedJson = Fixture("submission-properties-saved.sample.json");
        string? putBody = null;
        string? putUrl = null;
        string? putContentType = null;
        string? productType = null;

        using var handler = new RouteStubHandler(req =>
        {
            string pq = req.RequestUri!.PathAndQuery;
            if (req.Method == HttpMethod.Get && pq.Contains("/submissions/1152921505700000002?", StringComparison.Ordinal))
            {
                return JsonOk(detailJson);
            }

            if (req.Method == HttpMethod.Put && pq.EndsWith("/submissions/1152921505700000002/properties", StringComparison.Ordinal))
            {
                putUrl = pq;
                putBody = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                putContentType = req.Content.Headers.ContentType?.MediaType;
                productType = req.Headers.TryGetValues("x-product-type", out var pt) ? pt.FirstOrDefault() : null;
                return JsonOk(savedJson);
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        using var http = new HttpClient(handler);
        var client = new PartnerPortalClient(http);

        await client.SetPublishOptionsAsync("9TESTSTOREAPP1", "1152921505700000002", PartnerPublishMode.Immediate);

        Assert.Equal("/en-us/dashboard/product/api/9TESTSTOREAPP1/submissions/1152921505700000002/properties", putUrl);
        Assert.Equal("application/json", putContentType);
        Assert.Equal("Application", productType);
        using JsonDocument doc = JsonDocument.Parse(putBody!);
        JsonElement root = doc.RootElement;
        Assert.False(root.GetProperty("isManualPublish").GetBoolean());
        Assert.Equal("Updated", root.GetProperty("pageState").GetString());
        Assert.Equal("00010000000000000001", root.GetProperty("productId").GetString());
        Assert.Equal("1152921505700000002", root.GetProperty("submissionId").GetString());
        Assert.Equal("1601-01-01T00:00:00Z", root.GetProperty("releaseStartDatetime").GetString());
        Assert.Equal(0, root.GetProperty("releaseStartDateOffset").GetInt32());
        Assert.Equal(JsonValueKind.Array, root.GetProperty("partialReviews").ValueKind);
        Assert.Equal(JsonValueKind.Object, root.GetProperty("restrictedCapabilityNotes").ValueKind);
    }

    [Fact]
    public async Task SetPublishOptionsAsync_ThrowsDriftWhenResponseDoesNotReflectRequestedMode()
    {
        string detailJson = Fixture("submission-draft-created.sample.json");
        using var handler = new RouteStubHandler(req =>
        {
            if (req.Method == HttpMethod.Get)
            {
                return JsonOk(detailJson);
            }

            // Detail fixture has isManualPublish=true; requesting Immediate must not be accepted silently.
            return JsonOk(detailJson);
        });
        using var http = new HttpClient(handler);
        var client = new PartnerPortalClient(http);

        var ex = await Assert.ThrowsAsync<DecoException>(
            () => client.SetPublishOptionsAsync("9TESTSTOREAPP1", "1152921505700000002", PartnerPublishMode.Immediate));

        Assert.Equal("partner-api-drift", ex.Reason);
    }

    [Fact]
    public async Task UploadPackageAsync_RunsCapturedXfusFlowAndPollsUntilProcessed()
    {
        string tmpDir = Path.Combine(Path.GetTempPath(), "deco-partner-client-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmpDir);
        string filePath = Path.Combine(tmpDir, "SampleApp_1.1.1.0_multi.msixupload");
        await File.WriteAllBytesAsync(filePath, Encoding.UTF8.GetBytes("HelloWorld"));
        try
        {
            string createJson = Fixture("package-create.sample.json");
            string initJson = Fixture("package-upload-initialize.sample.json");
            string continueJson = Fixture("package-upload-continue.sample.json");
            string commitJson = Fixture("package-commit.sample.json");
            string processedJson = Fixture("package-processed.sample.json");
            const string packageId = "22222222-2222-2222-2222-222222222222";
            const string xfusId = "11111111-1111-1111-1111-111111111111";

            string? createBody = null;
            string? createContract = null;
            string? initBody = null;
            string? initClientType = null;
            string? initDelta = null;
            string? initTenant = null;
            var blockBodies = new Dictionary<string, byte[]>();
            var blockVersions = new Dictionary<string, string?>();
            string? continueBody = null;
            string? continueMethod = null;
            string? commitBody = null;
            string? commitContract = null;
            int packagePolls = 0;

            using var handler = new RouteStubHandler(req =>
            {
                string host = req.RequestUri!.Host;
                string path = req.RequestUri.PathAndQuery;

                if (req.Method == HttpMethod.Post && host == "partner.microsoft.com"
                    && path.StartsWith("/dashboard/product/packages/api/v2.0/packages?", StringComparison.Ordinal))
                {
                    createBody = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                    createContract = req.Headers.TryGetValues("ms-contract-version", out var cv) ? cv.FirstOrDefault() : null;
                    return TextOk(createJson);
                }

                if (req.Method == HttpMethod.Post && host == "upload.xboxlive.com"
                    && path == $"/api/v2/assets/{xfusId}/initialize")
                {
                    initBody = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                    initClientType = req.Headers.TryGetValues("X-MS-ClientType", out var ct) ? ct.FirstOrDefault() : null;
                    initDelta = req.Headers.TryGetValues("X-MS-EnableDeltaUploads", out var ed) ? ed.FirstOrDefault() : null;
                    initTenant = req.Headers.TryGetValues("Tenant", out var tn) ? tn.FirstOrDefault() : null;
                    return JsonOk(initJson);
                }

                if (req.Method == HttpMethod.Put && host == "blob.example.invalid")
                {
                    blockBodies[path] = req.Content!.ReadAsByteArrayAsync().GetAwaiter().GetResult();
                    blockVersions[path] = req.Headers.TryGetValues("x-ms-version", out var v) ? v.FirstOrDefault() : null;
                    return new HttpResponseMessage(HttpStatusCode.Created);
                }

                if (req.Method == HttpMethod.Post && host == "upload.xboxlive.com"
                    && path == $"/api/v2/assets/{xfusId}/continue")
                {
                    continueBody = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                    continueMethod = req.Headers.TryGetValues("UploadMethod", out var um) ? um.FirstOrDefault() : null;
                    return JsonOk(continueJson);
                }

                if (req.Method == HttpMethod.Post && path == $"/dashboard/product/packages/api/v2.0/packages/{packageId}/commit")
                {
                    commitBody = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                    commitContract = req.Headers.TryGetValues("ms-contract-version", out var cv2) ? cv2.FirstOrDefault() : null;
                    return TextOk(commitJson);
                }

                if (req.Method == HttpMethod.Get && path == $"/dashboard/product/packages/api/v2.0/packages/{packageId}")
                {
                    packagePolls++;
                    return TextOk(packagePolls == 1 ? commitJson : processedJson);
                }

                return new HttpResponseMessage(HttpStatusCode.NotFound);
            });
            using var http = new HttpClient(handler);
            var client = new PartnerPortalClient(
                http,
                packagePollInterval: TimeSpan.FromMilliseconds(1),
                packagePollTimeout: TimeSpan.FromSeconds(5));

            await client.UploadPackageAsync("9TESTSTOREAPP1", "1152921505700000002", filePath);

            using (JsonDocument doc = JsonDocument.Parse(createBody!))
            {
                Assert.Equal("SampleApp_1.1.1.0_multi.msixupload", doc.RootElement.GetProperty("FileName").GetString());
                Assert.Equal(JsonValueKind.Null, doc.RootElement.GetProperty("MarketGroupId").ValueKind);
            }

            Assert.Equal("1.0", createContract);
            Assert.Equal("js-xfusuploader", initClientType);
            Assert.Equal("true", initDelta);
            Assert.Equal("DCE", initTenant);
            using (JsonDocument doc = JsonDocument.Parse(initBody!))
            {
                JsonElement fp = doc.RootElement.GetProperty("fileProperties");
                Assert.Equal("SampleApp_1.1.1.0_multi.msixupload", fp.GetProperty("name").GetString());
                Assert.Equal(10, fp.GetProperty("size").GetInt64());
            }

            Assert.Equal(2, blockBodies.Count);
            (string block0Url, byte[] block0) = blockBodies.Single(kv => kv.Key.Contains("blockid=AAAAAAAAAAA%3D", StringComparison.Ordinal));
            (string block1Url, byte[] block1) = blockBodies.Single(kv => kv.Key.Contains("blockid=AQAAAAAAAAA%3D", StringComparison.Ordinal));
            Assert.Contains("comp=block", block0Url, StringComparison.Ordinal);
            Assert.Contains("comp=block", block1Url, StringComparison.Ordinal);
            Assert.Equal("HelloW", Encoding.UTF8.GetString(block0));
            Assert.Equal("orld", Encoding.UTF8.GetString(block1));
            Assert.All(blockVersions.Values, v => Assert.Equal("2026-06-06", v));

            Assert.Equal("\"\"", continueBody);
            Assert.Equal("2", continueMethod);
            using (JsonDocument doc = JsonDocument.Parse(commitBody!))
            {
                Assert.Equal(packageId, doc.RootElement.GetProperty("Id").GetString());
            }

            Assert.Equal("1.0", commitContract);
            Assert.Equal(2, packagePolls);
        }
        finally
        {
            try
            {
                Directory.Delete(tmpDir, recursive: true);
            }
            catch
            {
            }
        }
    }

    [Fact]
    public async Task UploadPackageAsync_ThrowsWhenPackageProcessingFails()
    {
        string tmpDir = Path.Combine(Path.GetTempPath(), "deco-partner-client-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmpDir);
        string filePath = Path.Combine(tmpDir, "SampleApp_1.1.1.0_multi.msixupload");
        await File.WriteAllBytesAsync(filePath, Encoding.UTF8.GetBytes("HelloWorld"));
        try
        {
            string createJson = Fixture("package-create.sample.json");
            string commitJson = Fixture("package-commit.sample.json");
            string failedJson = Fixture("package-failed.sample.json");
            string initNoBlocksJson = """
                {
                  "pendingBlocks": [],
                  "uploadedBytes": 10,
                  "status": 2,
                  "directUploadParameters": { "sasUri": "https://blob.example.invalid/asset?sv=2024&sig=redacted" }
                }
                """;

            using var handler = new RouteStubHandler(req =>
            {
                string path = req.RequestUri!.PathAndQuery;
                if (req.Method == HttpMethod.Post && path.StartsWith("/dashboard/product/packages/api/v2.0/packages?", StringComparison.Ordinal))
                {
                    return TextOk(createJson);
                }

                if (req.Method == HttpMethod.Post && path.EndsWith("/initialize", StringComparison.Ordinal))
                {
                    return JsonOk(initNoBlocksJson);
                }

                if (req.Method == HttpMethod.Post && path.EndsWith("/continue", StringComparison.Ordinal))
                {
                    return JsonOk(initNoBlocksJson);
                }

                if (req.Method == HttpMethod.Post && path.EndsWith("/commit", StringComparison.Ordinal))
                {
                    return TextOk(commitJson);
                }

                if (req.Method == HttpMethod.Get && path.StartsWith("/dashboard/product/packages/api/v2.0/packages/", StringComparison.Ordinal))
                {
                    return TextOk(failedJson);
                }

                return new HttpResponseMessage(HttpStatusCode.NotFound);
            });
            using var http = new HttpClient(handler);
            var client = new PartnerPortalClient(http, packagePollInterval: TimeSpan.FromMilliseconds(1));

            var ex = await Assert.ThrowsAsync<DecoException>(
                () => client.UploadPackageAsync("9TESTSTOREAPP1", "1152921505700000002", filePath));

            Assert.Equal("store-upload-failed", ex.Reason);
            Assert.Contains("ProcessFailed", ex.Message, StringComparison.Ordinal);
            Assert.Contains("signature is invalid", ex.Message, StringComparison.Ordinal);
        }
        finally
        {
            try
            {
                Directory.Delete(tmpDir, recursive: true);
            }
            catch
            {
            }
        }
    }

    [Theory]
    [InlineData("SubmitDraft")]
    [InlineData("GetPriceTierCatalog")]
    [InlineData("SetPricingDraft")]
    [InlineData("UpdateLocaleListing")]
    [InlineData("UploadScreenshot")]
    [InlineData("ReorderScreenshots")]
    [InlineData("DeleteScreenshot")]
    [InlineData("DeleteStalePackage")]
    public async Task UncapturedWriteEndpoints_FailLoudlyWithFallbackGuidance(string operation)
    {
        using var handler = new RouteStubHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound));
        using var http = new HttpClient(handler);
        var client = new PartnerPortalClient(http);

        var draft = new PartnerPricingDraft("tier", "EUR", 2.99m, false, []);
        var listing = new PartnerLocaleListingPatch("en-us", "desc", "short", "notes", ["f"], "studio");
        Func<Task> call = operation switch
        {
            "SubmitDraft" => () => client.SubmitDraftAsync("9TESTSTOREAPP1", "sub"),
            "GetPriceTierCatalog" => () => client.GetPriceTierCatalogAsync("9TESTSTOREAPP1", "sub"),
            "SetPricingDraft" => () => client.SetPricingDraftAsync("9TESTSTOREAPP1", "sub", draft),
            "UpdateLocaleListing" => () => client.UpdateLocaleListingAsync("9TESTSTOREAPP1", "sub", listing),
            "UploadScreenshot" => () => client.UploadScreenshotAsync("9TESTSTOREAPP1", "sub", "en-us", "01.png", 0),
            "ReorderScreenshots" => () => client.ReorderScreenshotsAsync("9TESTSTOREAPP1", "sub", "en-us", ["asset-1"]),
            "DeleteScreenshot" => () => client.DeleteScreenshotAsync("9TESTSTOREAPP1", "sub", "en-us", "asset-1"),
            "DeleteStalePackage" => () => client.DeleteStalePackageAsync("9TESTSTOREAPP1", "sub", "pkg-1"),
            _ => throw new InvalidOperationException(operation),
        };

        var ex = await Assert.ThrowsAsync<DecoException>(call);
        Assert.Equal("partner-api-not-captured", ex.Reason);
        Assert.Contains("--engine edge", ex.Message, StringComparison.Ordinal);
    }

    private static HttpResponseMessage JsonOk(string json) =>
        new(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };

    private static HttpResponseMessage TextOk(string json) =>
        new(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "text/plain"),
        };

    private sealed class RouteStubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(respond(request));
    }

    private sealed class StaticAuthProvider(PartnerAuthSecretPayload payload) : IPartnerAuthProvider
    {
        public string CachePath => "(memory)";

        public Task<PartnerAuthState> GetStatusAsync(CancellationToken ct = default) =>
            Task.FromResult(new PartnerAuthState(
                true, payload.Method, payload.AccountLabel, payload.TenantId, payload.ExpiresAtUtc, CachePath));

        public Task<PartnerAuthSecretPayload> AcquireSilentAsync(
            bool allowInteractiveAuth = false,
            CancellationToken ct = default) => Task.FromResult(payload);

        public Task SaveAsync(PartnerAuthSecretPayload p, CancellationToken ct = default) => Task.CompletedTask;

        public Task LogoutAsync(CancellationToken ct = default) => Task.CompletedTask;
    }
}
