# Part 9: tenant frontend CSRF scoping (F-15)

**Repo:** `Hrms--Web-application---front-end---v1` (`hrms-wms-2026/Hrms--Web-application---front-end---v1`), base branch `Development`.
**Suggested branch:** `fix/sec-f15-csrf-scope`. **Severity:** Low, hardening. **Effort:** S.

## Precondition

The local `Development` branch was 39 commits ahead of `origin/Development` on 2026-11-05 (tip `0dea4600`). This fix does not depend on those commits, but confirm the file below still matches before starting, and tell the user which base you used.

## Ground rules

- TDD: write the failing test first and watch it fail for the right reason.
- Do not weaken or skip tests or lint rules. Do not deploy. Do not merge.
- Stop and report if the code disagrees with this plan.

## Why

`src/app/core/interceptors/csrf.interceptor.ts` adds `X-CSRF-Token` to every non-GET `HttpClient` request, wherever it is going:

```ts
export const csrfInterceptor: HttpInterceptorFn = (req, next) => {
  if (SAFE_METHODS.includes(req.method)) {
    return next(req);
  }

  const document = inject(DOCUMENT);
  const token = readCsrfToken(document);

  if (!token) {
    return next(req);
  }

  return next(req.clone({ setHeaders: { [CSRF_HEADER]: token } }));
};
```

All calls appear to target the API today, so nothing leaks now. A future direct POST to a third party, such as a presigned upload or analytics, would send the session's CSRF token there.

## Do

Add the header only when the request goes to the API's origin.

**Compare origins by parsing, not `startsWith`.** The audit suggests `req.url.startsWith(environment.apiUrl)`, but `apiUrl` looks like `https://host/api/v1`, so `https://host/api/v1.evil.example/x` would pass.

- Relative URLs resolve against the page, so they count as same-origin.
- Parse with `new URL(req.url, document.location.origin)` and compare `.origin` to `new URL(environment.apiUrl, document.location.origin).origin`.
- A URL that cannot be parsed gets no token.

`environment.apiUrl` differs by environment: same-origin in production and staging, and `https://<host>:7229/api/v1` locally, which is a different origin from the SPA on port 4200. The comparison against `apiUrl`'s origin handles both. See `src/environments/environment-url.helper.ts`.

The login flow also relies on `onevo_legal_csrf`. Do not change `readCsrfToken`.

## Tests to write first

Add to the existing `src/app/core/interceptors/csrf.interceptor.spec.ts`:

- POST to `${environment.apiUrl}/x` carries the header.
- POST to a relative URL carries the header.
- POST to `https://example.com/x` does not.
- POST to `${environment.apiUrl}.evil.example/x` does not. This is the `startsWith` trap.
- GET to the API has no header (regression guard).
- No cookie means no header (regression guard).

## Verify

```bash
npm ci
```

```bash
npm test -- --watch=false --browsers=ChromeHeadless
```

Adjust the test flags if the repo's `ng test` setup differs, and say so.

```bash
npm run build
```

```bash
npm audit --omit=dev --audit-level=high
```

## Note on CI

The audit also asks for an `npm audit` CI gate in both frontends. This repo has no `.github/workflows` folder, so there is nowhere to add it. Report that rather than creating a workflow; adding CI to this repo is a separate team decision.

## Done when

Requests to any other origin carry no CSRF token, API requests still do, and the tests above pass.
