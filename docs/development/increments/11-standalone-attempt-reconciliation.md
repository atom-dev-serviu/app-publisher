# Standalone — closing an attempt before provisioning

The operator may explicitly reconcile a failed or interrupted **Standalone** attempt whose durable history never reached `ProvisioningStarted`. This is not rollback, adoption, cleanup, installation, or permission to repair arbitrary IIS state.

```powershell
app-publisher install NAME TAG ENV --root PATH --first-port PORT --reconcile-attempt=ATTEMPT_GUID
```

Use the same pinned Composition, tag, environment, deployment root and compatible binding parameters as the failed attempt. Include the same HTTPS certificate reference when applicable. Only repository credentials are needed; no package token is requested, and `--apply` is mutually exclusive.

The command validates the recorded identity and exact targets, takes the same exclusive root lock as installation, rejects unknown or post-provisioning phases, reobserves IIS and the target paths, checks conserved health without writing their files, and appends `ClosedWithoutInstallation` with scoped verification. Previously prepared targets must still be absent. The original events and attempt identity remain. No current-state transition is created by recovery. The command does not delete workspaces or touch owner configuration, site/pool settings, bindings or services. The lock only coordinates Publisher, not arbitrary external processes.

The recorded conclusion is limited to **Publisher's provisioning did not start and current target observations satisfy the narrow recovery criteria**. It does not prove arbitrary external build scripts had no side effects. Existing installations must still have their own successful origin journal and current health. Any attempt with uncertain provisioning/copy/start effects stays unresolved.

After successful closure, run preview separately. If the new preview is admissible, perform a separate explicit `--apply`. No retry is automatic. Preserve and investigate the original diagnostic.

## Verification

Regression cases cover legal preparation phase sequences and rejection of unknown/post-provisioning phases. The disposable IIS differential fixture simulates a legacy build-failure attempt, checks that admission refuses it before recovery, closes it without changing the installed participant or current-state, then performs a new differential installation. These tests do not verify a live SERVIU root.

The verified-state ledger is additionally checked for collisions before deployment effects. Full root-wide baseline migration and reconciliation after provisioning remain separate work.
