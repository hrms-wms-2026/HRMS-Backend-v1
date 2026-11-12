# Part 6: backend hardening (F-08, F-12, F-11, F-13, checklist rich text, F-14)

**Repo:** `HRMS-Backend-v1`. Six independent small fixes. **One commit per task; F-14 gets its own PR.** Each is effort S.

## Precondition

```bash
git merge-base --is-ancestor 8acf7097 HEAD && echo ok
```

If this fails, stop and report.

## Ground rules

- Read `CLAUDE.md`. TDD: write the failing test first and watch it fail for the right reason.
- Never use a shared or cloud database. Do not apply migrations. Do not deploy.
- Never weaken or skip tests, analyzers or architecture tests.
- Work on your own branch and do not merge it. Stop and report if the code disagrees with this plan.

## Task A: F-08, credentialed CORS trusts every subdomain (Medium)

**Evidence:** `CorsExtensions.cs` `IsAllowedOrigin` accepts any `*.{RootDomain}` origin with `AllowCredentials()`. `SameSite=Strict` does not stop this, because subdomains are the same site. XSS or a takeover on any subdomain could read authenticated JSON. Mutations are still protected by the session-bound CSRF token.

**Why the suffix match can go, in production:** the tenant SPA calls its own host. `environment-url.helper.ts` `buildApiUrl` uses the page's own protocol and hostname in production and staging. Same-origin calls need no CORS. Session exchange also posts to the SPA's own host. The admin console is on a different subdomain, so it must be listed explicitly in `AllowedOrigins`.

**Why it cannot simply be deleted:** local development runs the SPA on `https://acme.onexso.com:4200` and the API on port `7229`. That is cross-origin, and tenant hosts are dynamic, so `AllowedOrigins` cannot enumerate them.

**Do:** drop the suffix branch by default. Add a config flag such as `Cors:AllowRootDomainSubdomains`, default false, set true only in `appsettings.Development.json`.

**Tests first** (`IsAllowedOrigin` is `private`; expose via `internal` if `InternalsVisibleTo` allows):
- Flag off: `https://other.<root>` and `https://<root>` denied. An exact `AllowedOrigins` entry allowed.
- Flag on: subdomains allowed, for local development.

**Deployment (for a person), or the admin console breaks:** `AllowedOrigins` must contain the real admin console origin in staging and production. The base `appsettings.json` lists a stale `https://app.onevo.com`. Also do a DNS and subdomain-takeover review.

## Task B: F-12, production config validation only warns (Low)

**Evidence:** `ConfigurationStartupValidator.StartAsync` logs `[CONFIG]` warnings for a missing `Encryption:MasterKey` and others, so the API boots and fails later on first use. Only the tray secret is fatal.

**Do:** add a static `ValidateRequiredProductionConfiguration(configuration, environmentName)` called from `Program.cs:16-22`, following `ValidateTrayJwtSecret`, skipping local environments through `IsLocalValidationEnvironment`. Fatal keys: the existing `RequiredInProd = true` set (`ConnectionStrings:DefaultConnection`, `Encryption:MasterKey`, `Urls:AppBaseUrl`, `Urls:AdminConsoleBaseUrl`, `Email:FromAddress`), plus `Tenancy:RootDomain` and non-empty `AllowedOrigins`. Share one key list rather than duplicating it.

**Tests first:** Production missing each key throws, naming the key but never a value. Development does not throw. Check `ApiBootTestFactory` still boots.

**Deployment (for a person):** staging or production will refuse to start until these are set. Confirm them before release.

## Task C: F-11, permission-version check fails open (Low)

**Evidence:** `PermissionVersionMiddleware.cs` catches exceptions from `GetCurrentVersionAsync`, logs "failed open", and continues. It applies only to token callers carrying `perm_ver` on `/api/v1`. Cookie sessions rebuild permissions each request.

**Do:** on error, return 503 with the same JSON problem shape as the rest of the middleware. Keep the log line, and do not swallow `OperationCanceledException` from an aborted request as a 503 if that adds noise.

**Test first:** the version service throws: response is 503 and `_next` is not called.

## Task D: F-13, `employee` file owner policy ignores purpose (Low, latent)

**Evidence:** `EmployeeEntityAssetAccessPolicy.CanReadAsync` returns true for any employee in the tenant. Today every `employee` owner link is an avatar, which is intentionally tenant-wide, so nothing leaks now. A future sensitive file linked under this owner type would be readable by the whole tenant. Employee documents already use a separate `EmployeeDocumentAccessPolicy`, which is the good pattern.

**Do:** the smallest change that makes a wrong link fail closed. `GetFileQueryHandler` has `link.AssetPurpose` at the call site, but `IEntityAssetAccessPolicy.CanReadAsync(tenantId, ownerId, ct)` does not receive it. Either pass the purpose through the interface or add an architecture test that only `UploadPurposeCatalog.EmployeeAvatar` may link under owner type `employee`. Doing both is fine if the interface change stays small; there are several policy implementations.

**Test first:** a non-avatar purpose under `employee` is denied.

## Task E: checklist template descriptions skip `RichTextRules` (carried from 2026-10-27)

**Evidence:** `CLAUDE.md` requires `RichTextRules.HasActiveContent` on write for user-authored rich text. `CreateChecklistTemplateCommandValidator.cs` and `UpdateChecklistTemplateCommandValidator.cs` do not use it, and the frontend sanitizes only on load. See `docs/reports/security/2026-10-27-uat-hardening-report.md:34`.

**Do:** add the check for each task description, including nested ones, in both validators. Follow `TaskWriteService.cs` for usage.

**Test first:** both validators reject `<img src=x onerror=alert(1)>` in a task description and accept normal formatting.

## Task F: F-14, CI hardening (Low). Blocked until D5; own PR

**Evidence:** `.github/workflows/ci.yml` has no `permissions:` block, and uses tag-pinned `actions/checkout@v4`, `setup-dotnet@v4` and `upload-artifact@v4`.

**Do:** top-level `permissions: contents: read`; pin actions to full commit SHAs with a version comment; `persist-credentials: false` on checkout.

**Check first:** the "Determine changed files" step around line 64 may need git history or `pull-requests: read`, and may rely on persisted credentials. Add only the least permission it needs, at job level. The CI run on the PR is the test.

**Verify:** `actionlint` and `zizmor` if available, and CI stays green.

## Verify (all tasks)

Baseline at `8acf7097`: architecture 755/755, unit 7665/7665. Run long jobs in the background.

```bash
dotnet build src/ONEVO.Api/ONEVO.Api.csproj -c Release
```

```bash
dotnet test tests/ONEVO.Tests.Architecture/ONEVO.Tests.Architecture.csproj -c Release
```

```bash
dotnet test tests/ONEVO.Tests.Unit/ONEVO.Tests.Unit.csproj -c Release
```

Integration suite (needs Docker, run alone; otherwise report NOT RUN):

```bash
dotnet test tests/ONEVO.Tests.Integration/ONEVO.Tests.Integration.csproj -c Release
```

## Done when

Each task's test passes, gates are green, and the deployment notes for Tasks A and B are in the PR description.
