# Part 2: admin console, Angular upgrade, legal preview, MFA enrollment UI (F-09, F-10, F-02 UI)

**Repo:** `platform-administration` (`hrms-wms-2026/HRMS-Platform-Administration-Front-End-v1`), base branch `development` (`a6d3ee9` on 2026-11-05).
**Effort:** S + S + M. **Make three separate branches, one per finding,** in the order below.

## Ground rules

- TDD: write the failing test first and watch it fail for the right reason.
- Do not weaken or skip tests or lint rules. Do not deploy. Do not merge.
- There is **no Google sign-in UI in scope**. The console stays email + password + MFA by product decision.
- Stop and report if the code disagrees with this plan.

**Why this matters:** platform admin sessions can read and write every tenant's data, so XSS in this console is the highest-impact kind.

## Task A: F-09, Angular advisories (do first, ships alone)

**Evidence:** `node_modules/@angular/core` is 21.2.18; `package.json` declares `^21.2.0`. `npm audit --omit=dev` reported 6 production advisories, 4 high, all Angular, including a sanitization bypass via host bindings and i18n XSS. Fixed in 21.2.20 and later (router 21.2.25 and later). The tenant frontend is on 21.2.25 with 0 production advisories.

**Do:**
1. Upgrade all `@angular/*` runtime and build packages together to the same 21.2.x, at least 21.2.25. Update the lockfile.
2. Add a step to `.github/workflows/ci.yml` after `npm ci`: `npm audit --omit=dev --audit-level=high`.

**Do not** run `npm audit fix --force` or chase the dev-only advisories (the audit counted 69 total, 4 critical, mostly dev). List what remains in the PR.

**Done when:** `npm audit --omit=dev` shows 0 high and the verify commands pass. Verification is the test: there is no new unit test for a version bump.

## Task B: F-10, legal document preview

**Evidence:** `legal-document-detail.ts:77,105,132` calls `bypassSecurityTrustHtml` on server HTML, and `legal-document-detail.html:76` renders it with `[innerHTML]`, so scripts in that HTML could run in an admin's session. The backend validates on write with `LegalHtmlValidator`, so this is defence in depth.

**The notification template editor is already correct:** `notification-template-editor.html:276` uses `<iframe sandbox="" [srcdoc]>`. The audit lists it, but leave it alone.

**Do:** render the legal preview the same way as the notification editor: `<iframe title="..." sandbox="" referrerpolicy="no-referrer" [srcdoc]="previewHtml()">`, with no `allow-scripts`. Size it sensibly, since an iframe does not grow with its content.

**Test first:** a spec asserting the preview is an iframe with an empty `sandbox` attribute, and that no element in the component uses `[innerHTML]` with the document HTML, using a payload like `<img src=x onerror=...>`.

## Task C: F-02 UI, forced MFA enrollment

**Ships together with the backend part (Part 1). Do not release this alone, and do not release that alone.** If the backend field is not there yet, the UI simply never redirects, so it is safe to merge first.

**Backend contract:**
- `POST admin/v1/auth/login` and `GET admin/v1/auth/me` return `mfa_enrollment_required: boolean`.
- `mfa_required` keeps its meaning: a TOTP challenge is pending (202 from login, already handled).
- While `mfa_enrollment_required` is true, only `mfa/enable`, `mfa/confirm-setup`, `me` and `logout` succeed. Every other `admin/v1` route returns 403.
- After `mfa/confirm-setup` succeeds, the same session has full access. No new login is needed.

**Current code:**
- `core/auth/auth.service.ts`: `AdminSessionResponse` and `toAuthContext`.
- `core/auth/auth-context.model.ts`: `AuthContext`.
- `core/guards/auth.guard.ts`: checks `sessionService.isAuthenticated()` only.
- `modules/auth/feature/login/login.ts`: routes on `context.mfaRequired`, otherwise goes to `/`.
- `modules/auth/feature/mfa-setup/mfa-setup.ts`: existing screen, routed at `settings/mfa` inside the main layout.
- `core/auth/session-initializer.service.ts`: restores the session on refresh. Read it first; the same field must flow through.

**Do:**
1. Add `mfaEnrollmentRequired` to `AdminSessionResponse`, `toAuthContext` and `AuthContext`.
2. In `login.ts`, after `setSession`: if the flag is true, navigate to `/settings/mfa`, otherwise `/`.
3. Add a guard (for example `mfaEnrollmentGuard`) on the authenticated shell: when the flag is true, redirect every route except `settings/mfa` to it. It must not loop.
4. On `mfa-setup` success: reload the context with `loadContext()`, update the session and permission store, then navigate to `/`.
5. While enrollment is required, hide navigation and keep sign-out reachable, so a user is not trapped. Show a one-line reason on the setup screen.

**Tests first:**
- Guard: flag true redirects a normal route; flag true allows `settings/mfa`; flag false allows everything.
- Login: flag true navigates to `/settings/mfa`.
- `toAuthContext` maps the field, and a missing field becomes `false`.
- `mfa-setup`: success refreshes the context, so the flag clears.

## Verify

```bash
npm ci
```

```bash
npm run build -- --configuration production
```

```bash
npx jest --ci
```

```bash
npm audit --omit=dev --audit-level=high
```

```bash
npm run e2e
```

Playwright may not run in a cloud session. If not, report it as NOT RUN. Do not claim the UI works without it.

## Done when

- Task A: 0 high production advisories.
- Task B: no `[innerHTML]` path renders legal HTML.
- Task C: a non-enrolled admin can only reach enrollment and sign-out, and reaches the app after enrolling, with no extra login.
