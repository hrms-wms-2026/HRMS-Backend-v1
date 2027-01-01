using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.RepositoryInterfaces;
using ONEVO.Domain.Features.CoreHr.Entities;
using ONEVO.Infrastructure.Persistence;
using ONEVO.Tests.Integration.E2E;
using ONEVO.Tests.Integration.Support;
using ONEVO.Tests.Integration.Tenancy;
using Xunit;

namespace ONEVO.Tests.Integration.CoreHr.BulkOnboarding;

/// <summary>A bulk onboarding import through the real API, worker and database: two files, one interrupted worker, and
/// nobody created twice or lost.</summary>
[Collection(WebApplicationFactoryCollection.Name)]
public class BulkImportE2ETests : IAsyncLifetime
{
    private const string Slug = "import-e2e";
    private const string TenantHost = Slug + ".localhost";
    private const string Base = "/api/v1/onboarding/bulk-batches";
    private const string AdminHost = "admin.localhost";
    private const string OwnerEmail = "owner@import-e2e.test";
    private const string OwnerPassword = "OwnerPass@2026!";

    private static readonly Guid SeededPlanId = new("a1b2c3d4-0001-0001-0001-000000000001");

    private readonly CapturingEmailService _email = new();

    private IntegrationTestEnvironmentScope _environmentScope = null!;
    private E2ETestFactory _factory = null!;
    private HttpClient _client = null!;
    private string _adminCookie = null!;
    private string _adminCsrfToken = null!;

    private string _ownerCookie = null!;
    private string _ownerCsrf = null!;

    public async Task InitializeAsync()
    {
        var connectionString = Environment.GetEnvironmentVariable("CROWNUS_TEST_DB");
        if (string.IsNullOrWhiteSpace(connectionString))
            connectionString = await SharedSqlServerTemplate.CreateDatabaseAsync();
        else
            await AdminTestFactory.MigrateDatabaseAsync(connectionString);
        _environmentScope = new IntegrationTestEnvironmentScope(connectionString);

        _factory = new E2ETestFactory(connectionString, _email);
        _client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            HandleCookies = false
        });

        await WaitForSeedersAsync();
        var adminSession = await PlatformAdminTestSignIn.SignInAsync(
            _client, "test_admin@onevo.dev", "test_password_123", AdminHost);
        _adminCsrfToken = adminSession.CsrfToken;
        _adminCookie = adminSession.SessionCookie;
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        _factory.Dispose();
        await _environmentScope.DisposeAsync();
    }

    private Guid _legalEntityId;
    private Guid _departmentId;
    private Guid _developerId;
    private string _run = null!;

    /// <summary>The user story of the design: a first file leaves some people unresolved, a corrected file finishes them
    /// and proposes a change to someone the first file created. Nobody is created twice on the way.</summary>
    [Fact]
    public async Task Import_corrected_and_confirmed_twice_creates_everyone_once()
    {
        await SetUpCompanyAsync();

        // ---- First file: the manager comes after the person who reports to them, and one email is wrong.
        var roster = "First name,Last name,Work email,Employee number,Start date,Employment type,Position,Reporting manager,Notes\n"
            + "Dev,One,dev@example.com,N-1,2026-09-01,Full-time,Developer,lead@example.com,x\n"
            + "Lead,Two,lead@example.com,N-2,2026-09-01,Full-time,Developer,,x\n"
            + "Bad,Three,bad.example.com,N-3,2026-09-01,Full-time,Developer,,x\n"
            + "Late,Four,late@example.com,N-4,2026-09-01,Full-time,Developer,,x\n";
        var uploaded = await UploadAsync("", roster, ("legalEntityId", _legalEntityId.ToString()));
        _run = $"{Base}/{uploaded.GetProperty("id").GetGuid()}";
        uploaded.GetProperty("runNumber").GetInt32().Should().Be(1);

        await MapAsSuggestedAsync();
        var people = await GetJsonAsync($"{_run}/records");
        // Two places are free, so the last complete person waits as well.
        Counts(people, "total", "ready", "unresolved").Should().Equal(4, 2, 2);
        Person(people, "Bad").GetProperty("issues")[0].GetProperty("code").GetString().Should().Be("EMAIL_INVALID");
        Person(people, "Late").GetProperty("issues")[0].GetProperty("code").GetString().Should().Be("POSITION_CAPACITY");
        (await EmployeeEmailsAsync()).Should().BeEmpty("nothing is created before it is confirmed");

        // ---- Raise the capacity as part of the import; the position itself does not change yet.
        await PostOkAsync($"{_run}/org-changes", new { type = "increase_capacity", positionId = _developerId, capacity = 3 });
        Counts(await GetJsonAsync($"{_run}/records"), "ready", "unresolved").Should().Equal(3, 1);
        (await CapacityAsync()).Should().Be(2);

        var tree = await GetJsonAsync($"{_run}/hierarchy");
        tree.GetProperty("nodes").GetArrayLength().Should().Be(3);

        // ---- Confirm, twice at once: one job, one set of employees.
        var preflight = await PostOkAsync($"{_run}/preflight", new { });
        preflight.GetProperty("createCount").GetInt32().Should().Be(3);
        preflight.GetProperty("orgChanges").GetArrayLength().Should().Be(1);
        var confirm = new { planId = preflight.GetProperty("planId").GetGuid(), acknowledgeCreates = true, acknowledgeUpdates = false };
        var answers = await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => SendAsync(HttpMethod.Post, $"{_run}/finalize", confirm)));
        answers.Should().Contain(a => a.StatusCode == HttpStatusCode.Accepted);
        answers.Should().OnlyContain(a => a.StatusCode == HttpStatusCode.Accepted || a.StatusCode == HttpStatusCode.Conflict);
        var job = await WaitForJobAsync();
        job.GetProperty("created").GetInt32().Should().Be(3, job.ToString());
        (await CapacityAsync()).Should().Be(3);
        (await EmployeeEmailsAsync()).Should().BeEquivalentTo("dev@example.com", "lead@example.com", "late@example.com");
        var run = await GetJsonAsync(_run);
        run.GetProperty("status").GetString().Should().Be("partially_completed");
        run.GetProperty("counts").GetProperty("unresolved").GetInt32().Should().Be(1);
        run.GetProperty("revisions")[0].GetProperty("readyNewCount").GetInt32().Should().Be(3, "the reviewed numbers are history");

        // Confirming the same plan again later answers with the same job.
        (await SendAsync(HttpMethod.Post, $"{_run}/finalize", confirm)).StatusCode.Should().Be(HttpStatusCode.Accepted);

        await InterruptLastStepAsync();
        await WaitForJobAsync();
        (await EmployeeEmailsAsync()).Should().HaveCount(3, "a repeated step finds the work an interrupted one already did");

        // ---- Second file: our own download, corrected, plus a new surname for someone already onboarded.
        var download = await SendAsync(HttpMethod.Get, $"{_run}/downloads/full?format=csv", null);
        download.StatusCode.Should().Be(HttpStatusCode.OK);
        var corrected = (await download.Content.ReadAsStringAsync()).Replace("bad.example.com", "bad@example.com").Replace("Dev,One", "Dev,Onassis");
        corrected.Should().Contain("bad@example.com").And.Contain("Onassis");
        await UploadAsync($"{_run[Base.Length..]}/revisions", corrected, ("uploadMode", "full_roster"), ("reuseMapping", "false"), ("detectDifferences", "true"));
        await MapAsSuggestedAsync();
        people = await GetJsonAsync($"{_run}/records");
        people.GetProperty("total").GetInt32().Should().Be(4, "every row is recognised as someone from the first file");

        // Without a free place the corrected person still waits; nobody already there is counted again.
        Person(people, "Bad").GetProperty("issues")[0].GetProperty("code").GetString().Should().Be("POSITION_CAPACITY");
        await PostOkAsync($"{_run}/org-changes", new { type = "increase_capacity", positionId = _developerId, capacity = 4 });

        var differences = await GetJsonAsync($"{_run}/differences");
        differences.GetArrayLength().Should().Be(1);
        var changed = differences[0].GetProperty("record").GetProperty("id").GetGuid();
        differences[0].GetProperty("differences").EnumerateArray().Select(d => d.GetProperty("fieldKey").GetString()).Should().Equal("lastName");
        (await PostOkAsync($"{_run}/preflight", new { })).GetProperty("updateEmployeeCount").GetInt32()
            .Should().Be(0, "an undecided change is never applied");
        await PostOkAsync($"{_run}/decisions", new { decisions = new[] { new { recordId = changed, fieldKey = "lastName", choice = "apply_proposal" } } });

        preflight = await PostOkAsync($"{_run}/preflight", new { });
        Numbers(preflight, "createCount", "updateEmployeeCount", "unresolvedCount").Should().Equal(1, 1, 0);
        var stale = preflight.GetProperty("planId").GetGuid();
        await SendAsync(HttpMethod.Patch, $"{_run}/records",
            new { recordIds = new[] { Person(await GetJsonAsync($"{_run}/records"), "Bad").GetProperty("id").GetGuid() }, changes = new { firstName = "Good" } });
        (await SendAsync(HttpMethod.Post, $"{_run}/finalize", new { planId = stale, acknowledgeCreates = true, acknowledgeUpdates = true }))
            .StatusCode.Should().Be(HttpStatusCode.Conflict, "what is confirmed must be what was shown");
        preflight = await PostOkAsync($"{_run}/preflight", new { });
        (await SendAsync(HttpMethod.Post, $"{_run}/finalize",
            new { planId = preflight.GetProperty("planId").GetGuid(), acknowledgeCreates = true, acknowledgeUpdates = true }))
            .StatusCode.Should().Be(HttpStatusCode.Accepted);
        job = await WaitForJobAsync();
        Numbers(job, "created", "updated", "failed").Should().Equal(1, 1, 0);

        run = await GetJsonAsync(_run);
        run.GetProperty("status").GetString().Should().Be("completed", run.ToString());
        run.GetProperty("revisions").GetArrayLength().Should().Be(2);
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var employees = await db.Employees.IgnoreQueryFilters().Where(e => e.LegalEntityId == _legalEntityId).ToDictionaryAsync(e => e.Email);
            employees.Should().HaveCount(4);
            employees["dev@example.com"].LastName.Should().Be("Onassis");
            employees["bad@example.com"].FirstName.Should().Be("Good");
        }

        await CheckArchiveAsync();
    }

    [Fact]
    public async Task Import_without_a_free_seat_waits_and_keeps_everyone()
    {
        await SetUpCompanyAsync(seats: 1);
        var uploaded = await UploadAsync("", "First name,Last name,Work email,Employee number,Start date,Employment type,Position\n"
            + "Ann,One,ann@example.com,N-1,2026-09-01,Full-time,Developer\nBen,Two,ben@example.com,N-2,2026-09-01,Full-time,Developer\n",
            ("legalEntityId", _legalEntityId.ToString()));
        _run = $"{Base}/{uploaded.GetProperty("id").GetGuid()}";
        await MapAsSuggestedAsync();
        var preflight = await PostOkAsync($"{_run}/preflight", new { });
        preflight.GetProperty("warnings").GetArrayLength().Should().BeGreaterThan(0);
        await PostOkAsync($"{_run}/finalize", new { planId = preflight.GetProperty("planId").GetGuid(), acknowledgeCreates = true, acknowledgeUpdates = false }, 202);

        var job = await WaitForJobAsync();

        (job.GetProperty("created").GetInt32() + job.GetProperty("waiting").GetInt32()).Should().Be(2, job.ToString());
        job.GetProperty("waiting").GetInt32().Should().BeGreaterThan(0);
        (await GetJsonAsync(_run)).GetProperty("counts").GetProperty("total").GetInt32().Should().Be(2);
    }

    private async Task CheckArchiveAsync()
    {
        await PostOkAsync($"{_run}/archive", new { acknowledgeUnresolved = false });
        (await SendAsync(HttpMethod.Post, $"{_run}/preflight", new { })).StatusCode.Should().Be(HttpStatusCode.Conflict);
        Counts(await GetJsonAsync($"{Base}?legalEntityId={_legalEntityId}&tab=archived"), "all", "archived").Should().Equal(0, 1);
        await PostOkAsync($"{_run}/restore", new { });
        (await GetJsonAsync($"{Base}?legalEntityId={_legalEntityId}")).GetProperty("total").GetInt32().Should().Be(1);
        (await GetJsonAsync($"{_run}/history")).EnumerateArray().Select(e => e.GetProperty("eventType").GetString())
            .Should().Contain(["confirmed", "processed", "downloaded", "archived", "restored"]);

        // Another company never sees it.
        using var scope = _factory.Services.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<IBulkImportRepository>();
        (await repository.GetRunAsync(Guid.NewGuid(), Guid.Parse(_run[(Base.Length + 1)..]), default)).Should().BeNull();
    }

    private async Task SetUpCompanyAsync(int seats = 10)
    {
        await SignInNewOwnerAsync(seats);
        _legalEntityId = FirstId(await GetJsonAsync("/api/v1/org/legal-entities"));
        _departmentId = (await PostOkAsync($"/api/v1/org/legal-entities/{_legalEntityId}/departments",
            new { name = "Software Engineering", code = "SE" })).GetProperty("id").GetGuid();
        _developerId = (await PostOkAsync($"/api/v1/org/legal-entities/{_legalEntityId}/positions",
            new { departmentId = _departmentId, name = "Developer", code = "DEV", maxOccupancy = 2 })).GetProperty("id").GetGuid();
    }

    private async Task<JsonElement> UploadAsync(string path, string csv, params (string Name, string Value)[] fields)
    {
        using var form = new MultipartFormDataContent { { new ByteArrayContent(System.Text.Encoding.UTF8.GetBytes(csv)), "file", "roster.csv" } };
        foreach (var (name, value) in fields)
            form.Add(new StringContent(value), name);
        using var request = new HttpRequestMessage(HttpMethod.Post, Base + path) { Content = form };
        request.Headers.Host = TenantHost;
        request.Headers.Add("Cookie", _ownerCookie);
        request.Headers.Add("X-CSRF-Token", _ownerCsrf);
        var response = await _client.SendAsync(request);
        var json = await ReadJsonAsync(response);
        ((int)response.StatusCode).Should().BeInRange(200, 201, json.ToString());
        return json;
    }

    /// <summary>Accepts what the mapping step suggests, with the company's first work mode for everyone.</summary>
    private async Task MapAsSuggestedAsync()
    {
        var view = await GetJsonAsync($"{_run}/mapping");
        var workModeId = FirstId(await GetJsonAsync($"/api/v1/attendance/legal-entities/{_legalEntityId}/work-modes"));
        var saved = await SendAsync(HttpMethod.Put, $"{_run}/mapping", new
        {
            mapping = view.GetProperty("columns").EnumerateArray().Select(c => new
            {
                index = c.GetProperty("index").GetInt32(),
                fieldKey = c.GetProperty("suggestedFieldKey").GetString(),
            }),
            options = new { dateFormats = new { }, defaultWorkModeId = workModeId },
            validate = true,
        });
        saved.StatusCode.Should().Be(HttpStatusCode.OK, await saved.Content.ReadAsStringAsync());
    }

    private async Task<JsonElement> WaitForJobAsync()
    {
        var deadline = DateTime.UtcNow.AddSeconds(90);
        JsonElement job = default;
        while (DateTime.UtcNow < deadline)
        {
            job = await GetJsonAsync($"{_run}/job");
            if (job.GetProperty("status").GetString() == "completed")
                return job;
            await Task.Delay(500);
        }
        throw new TimeoutException($"The import did not finish: {job}");
    }

    /// <summary>The server stopped after the last person was created but before that was written down.</summary>
    private async Task InterruptLastStepAsync()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var action = await db.Set<BulkOnboardingAction>().IgnoreQueryFilters().OrderByDescending(a => a.Sequence).FirstAsync();
        action.Status = BulkOnboardingActionStatus.Processing;
        action.CompletedAt = null;
        var record = await db.Set<BulkOnboardingBatchRow>().IgnoreQueryFilters().SingleAsync(r => r.Id == action.RecordId);
        record.RecordStatus = BulkOnboardingRecordStatus.Processing;
        record.OnboardedAt = null;
        record.EmployeeId = null;
        var job = await db.Set<BulkOnboardingJob>().IgnoreQueryFilters().SingleAsync(j => j.Id == action.JobId);
        job.Status = BulkOnboardingJobStatus.Processing;
        job.CompletedAt = null;
        (await db.Set<BulkOnboardingBatch>().IgnoreQueryFilters().SingleAsync()).RunStatus = BulkOnboardingRunStatus.Processing;
        await db.SaveChangesAsync();
    }

    private async Task<List<string>> EmployeeEmailsAsync()
    {
        using var scope = _factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Employees.IgnoreQueryFilters()
            .Where(e => e.LegalEntityId == _legalEntityId).Select(e => e.Email).ToListAsync();
    }

    private async Task<int> CapacityAsync()
    {
        using var scope = _factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Positions.IgnoreQueryFilters()
            .Where(p => p.Id == _developerId).Select(p => p.MaxOccupancy).SingleAsync();
    }

    private static JsonElement Person(JsonElement list, string firstName) => list.GetProperty("items").EnumerateArray()
        .Single(p => p.GetProperty("name").GetString()!.StartsWith(firstName + " ", StringComparison.Ordinal));

    private static List<int> Counts(JsonElement list, params string[] names) => Numbers(list.GetProperty("counts"), names);

    private static List<int> Numbers(JsonElement json, params string[] names) => names.Select(n => json.GetProperty(n).GetInt32()).ToList();

    private async Task SignInNewOwnerAsync(int seatCount)
    {
        var created = await SendAsync(HttpMethod.Post, "/admin/v1/tenants", CreateTenantBody(), host: AdminHost,
            cookie: _adminCookie, csrf: _adminCsrfToken, idempotencyKey: Guid.NewGuid().ToString());
        var createdBody = await ReadJsonAsync(created);
        created.StatusCode.Should().Be(HttpStatusCode.Created, createdBody.ToString());
        var tenantId = createdBody.GetProperty("tenantId").GetGuid();

        var token = await WaitForInviteTokenAsync();
        token.Should().NotBeNullOrEmpty();

        var accept = await SendAsync(HttpMethod.Post, $"/api/v1/auth/invitations/{token}/accept-password", new
        {
            password = OwnerPassword,
            confirm_password = OwnerPassword,
            acceptances = new[]
            {
                new { document_type = "terms", version = "1.0", decision = "accepted" },
                new { document_type = "privacy_notice", version = "1.0", decision = "acknowledged" }
            }
        }, cookie: null);
        accept.StatusCode.Should().Be(HttpStatusCode.OK, await accept.Content.ReadAsStringAsync());
        var cookies = ParseSetCookies(accept);

        var confirm = await SendAsync(HttpMethod.Patch, $"/admin/v1/tenants/{tenantId}/provision/confirm",
            new { confirm = true }, host: AdminHost, cookie: _adminCookie, csrf: _adminCsrfToken);
        confirm.StatusCode.Should().Be(HttpStatusCode.NoContent);

        // A seat policy, as a live tenant has; without one finalize refuses with 422.
        var seats = await SendAsync(HttpMethod.Patch, $"/admin/v1/tenants/{tenantId}/subscription",
            new { included_seats = seatCount, overage_allowed = false }, host: AdminHost, cookie: _adminCookie, csrf: _adminCsrfToken);
        seats.IsSuccessStatusCode.Should().BeTrue(await seats.Content.ReadAsStringAsync());

        _ownerCsrf = Uri.UnescapeDataString(cookies["crownus_csrf"]);
        _ownerCookie = $"crownus_session={cookies["crownus_session"]}; crownus_csrf={cookies["crownus_csrf"]}";
    }

    private static object CreateTenantBody() => new
    {
        company_name = "Import E2E Company",
        slug = Slug,
        industry_profile = "technology",
        company_size_range = "51-200",
        legal_entity_name = "Import E2E (Pvt) Ltd",
        registration_number = "PV88889",
        country = "LK",
        timezone = "Asia/Colombo",
        currency = "LKR",
        subscription = new { plan_id = SeededPlanId, billing_cycle = "monthly", commercial_model = "standard" },
        owner_invite = new
        {
            email = OwnerEmail,
            first_name = "Self",
            last_name = "Owner",
            completion_methods = new[] { "password" }
        }
    };

    /// <summary>The id of the first row of a list response, whether it is a bare array or wrapped in items.</summary>
    private static Guid FirstId(JsonElement list)
    {
        var rows = list.ValueKind == JsonValueKind.Array ? list : list.GetProperty("items");
        rows.GetArrayLength().Should().BeGreaterThan(0, list.ToString());
        return rows[0].GetProperty("id").GetGuid();
    }

    private async Task<string?> WaitForInviteTokenAsync()
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (DateTime.UtcNow < deadline)
        {
            var token = _email.LastInviteToken();
            if (!string.IsNullOrEmpty(token))
                return token;
            await Task.Delay(250);
        }
        return null;
    }

    private async Task WaitForSeedersAsync()
    {
        await using (var migrateScope = _factory.Services.CreateAsyncScope())
        {
            var migrateDb = migrateScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            await migrateDb.Database.MigrateAsync();
        }

        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (DateTime.UtcNow < deadline)
        {
            using var scope = _factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            try
            {
                var permissionsReady = await db.Set<ONEVO.Domain.Features.Auth.Entities.Permission>().AnyAsync();
                var planReady = await db.Set<ONEVO.Domain.Features.SharedPlatform.Entities.SubscriptionPlan>()
                    .AnyAsync(p => p.Id == SeededPlanId);
                if (permissionsReady && planReady)
                    return;
            }
            catch
            {
                // Schema not created yet; keep polling.
            }
            await Task.Delay(250);
        }

        throw new TimeoutException("Seeders did not finish within 30s (permissions / subscription plan missing).");
    }

    private async Task<JsonElement> GetJsonAsync(string path)
    {
        var response = await SendAsync(HttpMethod.Get, path, body: null);
        var json = await ReadJsonAsync(response);
        response.StatusCode.Should().Be(HttpStatusCode.OK, $"{path}: {json}");
        return json;
    }

    private async Task<JsonElement> PostOkAsync(string path, object body, int highest = 201)
    {
        var response = await SendAsync(HttpMethod.Post, path, body);
        var json = await ReadJsonAsync(response);
        ((int)response.StatusCode).Should().BeInRange(200, highest, $"{path}: {json}");
        return json;
    }

    private Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, object? body)
        => SendAsync(method, path, body, cookie: _ownerCookie, host: TenantHost, csrf: _ownerCsrf);

    private async Task<HttpResponseMessage> SendAsync(
        HttpMethod method, string path, object? body, string? cookie, string host = TenantHost,
        string? csrf = null, string? idempotencyKey = null)
    {
        using var request = new HttpRequestMessage(method, path);
        request.Headers.Host = host;
        if (cookie is not null)
            request.Headers.Add("Cookie", cookie);
        if (csrf is not null)
            request.Headers.Add("X-CSRF-Token", csrf);
        if (idempotencyKey is not null)
            request.Headers.Add("Idempotency-Key", idempotencyKey);
        if (body is not null)
            request.Content = JsonContent.Create(body);
        return await _client.SendAsync(request);
    }

    private static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        return string.IsNullOrWhiteSpace(text) ? default : JsonDocument.Parse(text).RootElement.Clone();
    }

    private static Dictionary<string, string> ParseSetCookies(HttpResponseMessage response)
    {
        var cookies = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!response.Headers.TryGetValues("Set-Cookie", out var values))
            return cookies;
        foreach (var raw in values)
        {
            var pair = raw.Split(';', 2)[0];
            var idx = pair.IndexOf('=');
            if (idx > 0)
                cookies[pair[..idx].Trim()] = pair[(idx + 1)..].Trim();
        }
        return cookies;
    }
}
