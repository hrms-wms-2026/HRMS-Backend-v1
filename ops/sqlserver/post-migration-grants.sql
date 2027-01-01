-- Privileged step, run after migrations. crownus_app gets data access and one procedure, nothing
-- else: never db_owner, never ALTER ANY SECURITY POLICY, never SELECT on schema rls.
USE [$(DB_NAME)];
GRANT SELECT, INSERT, UPDATE, DELETE ON SCHEMA::dbo TO crownus_app;
GRANT EXECUTE ON auth_internal.auth_lookup_base_login_candidates TO crownus_app;
-- Audit tables are append-only (security findings F-07, PA-SEC-002): the app may insert and read audit
-- rows, never change or remove them. DENY overrides the schema-wide GRANT above. Their foreign keys are
-- NO ACTION, because a cascading SET NULL would rewrite audit rows without a permission check.
DENY UPDATE, DELETE ON dbo.platform_audit_logs TO crownus_app;
DENY UPDATE, DELETE ON dbo.audit_logs TO crownus_app;
DENY UPDATE, DELETE ON dbo.platform_auth_events TO crownus_app;
DENY UPDATE, DELETE ON dbo.billing_audit_logs TO crownus_app;
GRANT SELECT (tenant_id, id, normalized_email, is_active, is_deleted, password_hash)
    ON dbo.users TO crownus_auth_base_login_fn_owner;
GRANT SELECT (id, slug, name, status) ON dbo.tenants TO crownus_auth_base_login_fn_owner;
-- Pre-tenant Google login lookup (auth_lookup_google_login_candidates).
GRANT EXECUTE ON auth_internal.auth_lookup_google_login_candidates TO crownus_app;
-- Startup RLS policy check (SEC-00 finding 6, DEC-267). crownus_app runs the fixed procedure and still has no
-- right on schema rls; only the no-login owner may read policy and table metadata, never row data.
GRANT VIEW DEFINITION ON SCHEMA::rls TO crownus_rls_check_owner;
GRANT VIEW DEFINITION ON SCHEMA::dbo TO crownus_rls_check_owner;
GRANT EXECUTE ON security_internal.rls_uncovered_tables TO crownus_app;
GRANT SELECT (tenant_id, user_id, provider, provider_subject)
    ON dbo.user_external_identities TO crownus_auth_base_login_fn_owner;
GRANT SELECT (tenant_id, google_completion_allowed, allowed_login_domains_json)
    ON dbo.tenant_auth_policies TO crownus_auth_base_login_fn_owner;
GO
