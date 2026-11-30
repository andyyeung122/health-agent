> Parked 2026-11-30: `cloud` now comes after `payments` (see spec/capability-map.md). Not started; nothing was created in Azure. Revisit with a delta for identity/bills/payments resources.

# Implementation Plan: cloud

Source spec: [spec/SPEC-cloud.md](../../spec/SPEC-cloud.md)
Task details: [cloud-todo-parked.md](cloud-todo-parked.md)
Previous plans: this folder

## Overview

Stand up Azure staging bottom-up, in the same order a request needs it: shared services
(registry, Key Vault, identities, budget) → database → Container Apps → CI deploy. Every
infrastructure step is `what-if` first, then `create` only after you say go. The trial clock is
the main constraint, so C0 measures how much time is left before anything is created.

## Dependency Graph

```
C0 preflight: az CLI, sign-in, trial end date, providers, PG18 in eastus2, budget support
 └── C1 Bicep: Log Analytics, ACR, Key Vault, 2 identities + roles, budget
      └── C2 Bicep: PostgreSQL 18 + firewall + secrets in Key Vault
           └── C3 first images pushed by hand → Bicep: Container Apps env, web/portal/api, migrate job
                └── C4 GitHub `staging` environment + `deploy` job in ci.yml
                     └── C5 local run against staging, cost check, docs
                          └── C6 teardown + rebuild drill (criterion 8)
```

Strictly sequential: each layer needs the one before it to exist.

## Architecture Decisions

- **One `infra/main.bicep`** (plus `main.bicepparam`), grown task by task. Split into modules
  only if it gets hard to read.
- **Globally unique names** (ACR, Key Vault, Postgres) get a `uniqueString(resourceGroup().id)`
  suffix. Key Vault soft-delete keeps a deleted vault's name reserved, so the rebuild in C6
  would otherwise collide.
- **Two user-assigned identities:** `id-apps` (AcrPull, Key Vault Secrets User; used by the apps
  and the job) and `id-deploy` (federated credential for `repo:andyyeung122/health-agent:environment:staging`;
  AcrPush, plus rights to update this resource group's Container Apps and job). Your own account
  gets Key Vault Secrets User, for the local-run command.
- **The DB password** is a `@secure()` parameter typed at the `create` prompt. Bicep writes it
  and the full connection string into Key Vault; it's never stored anywhere else.
- **Bootstrap images:** Container Apps can't be created without an image. C3 pushes the first
  images from your machine, tagged with the current commit SHA, and passes that tag to Bicep.
- **Infra re-runs must not roll back releases:** after CI has deployed, `imageTag` for a
  re-run is read from the running `api` app (a command in the README section of the spec), not typed.
- **Release order in CI:** push images → update and start the `migrate` job, wait for Succeeded
  → update `api` → `portal` → `web` → smoke-test the public URL, with retries for the cold start.

## Task List

### Phase 1: Shared services and data
- [ ] C0: Preflight (no resources created)
- [ ] C1: Bicep — Log Analytics, ACR, Key Vault, identities, budget
- [ ] C2: Bicep — PostgreSQL 18, firewall, Key Vault secrets

### Checkpoint A: data layer in Azure
- [ ] You can `psql` into staging with `sslmode=require`; `what-if` shows no drift
- [ ] Review with you

### Phase 2: App running in Azure
- [ ] C3: First image push + Container Apps environment, 3 apps, migrate job

### Checkpoint B: staging works, deployed by hand
- [ ] Public URL shows the 4 bills; `api`/`portal` not reachable from the internet
- [ ] Review with you

### Phase 3: Releases from CI
- [ ] C4: GitHub `staging` environment + `deploy` job
- [ ] C5: Local run against staging, cost check, docs

### Checkpoint C: cloud complete
- [ ] Spec criteria 1–7 and 9 pass
- [ ] Review with you

### Phase 4: Teardown drill
- [ ] C6: `az group delete`, rebuild from Bicep + one release, then decide whether to keep it running until the trial ends

## Risks and Mitigations

| Risk | Impact | Mitigation |
|------|--------|------------|
| Too little trial time left | High | C0 reads the trial end date. If fewer than ~10 days remain, we stop and replan before creating anything. |
| Budgets not available on a free-trial subscription | Low | C0 checks. Fallback from the spec: a weekly Cost Management check. |
| PG 18 not offered for B1ms in East US 2 | Med | C0 checks with `list-skus`; if missing, ask (spec decision is 18 everywhere). |
| Resource providers not registered (`Microsoft.App`, etc.) | Low | C0 registers them; it's free and idempotent. |
| No built-in role that is exactly "update Container Apps in this group" | Med | C1 checks built-in roles. If none fits, a small custom role in Bicep; never Contributor on the subscription. |
| Container Apps internal name resolution (`http://portal`, `http://api`) differs from Compose | Med | C3 verifies from inside the environment. Fallback is the apps' internal FQDNs from Bicep outputs. |
| Cold start makes CI's smoke test flaky | Med | Retry the curl for up to ~2 minutes. |
| `migrate` job can't read the Key Vault secret | Med | Same identity and secret reference as `api`; C3 runs the job by hand before CI ever does. |
| A deleted Key Vault blocks the rebuild in C6 | Med | Unique-suffix names, or `az keyvault purge` (asked first) |
| Accidental spend | Low | $1 budget alert (or weekly check); scale to zero; teardown deadline from C0 |

## Open Questions

None.
