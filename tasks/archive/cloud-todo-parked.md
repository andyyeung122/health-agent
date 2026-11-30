> Parked 2026-11-30: `cloud` now comes after `payments` (see spec/capability-map.md). Not started; nothing was created in Azure. Revisit with a delta for identity/bills/payments resources.

# Tasks: cloud

Source: [spec/SPEC-cloud.md](../../spec/SPEC-cloud.md) · Plan: [cloud-plan-parked.md](cloud-plan-parked.md)

Done means: acceptance criteria met, verification passes, existing tests still pass, work
committed. Every `az deployment group create`, push, GitHub setting and `az group delete`
is confirmed with you first. Steps marked **(you)** need your browser or an interactive
sign-in. Type those as `! <command>` so the output lands in the conversation.

---

## Phase 1: Shared services and data

### - [ ] C0: Preflight (no resources created)

**Description:** Install the Azure CLI, sign in, and check every assumption that could block or
cost money before anything exists.

**Acceptance criteria:**
- [ ] `az version` works; `az account show` shows the free-trial subscription.
- [ ] Trial end date recorded here: `____` (portal → Subscriptions). Enough days left to finish C1–C6.
- [ ] Providers registered: `Microsoft.App`, `Microsoft.OperationalInsights`, `Microsoft.ContainerRegistry`,
      `Microsoft.KeyVault`, `Microsoft.DBforPostgreSQL`, `Microsoft.ManagedIdentity`, `Microsoft.Consumption`.
- [ ] PostgreSQL 18 on `Standard_B1ms` is offered in `eastus2`.
- [ ] Whether a budget can be created on this subscription is known; if not, the weekly-check fallback is noted.
- [ ] Your public IP is noted for the DB firewall.

**Verification:**
- [ ] **(you)** `! winget install Microsoft.AzureCLI` and `! az login`
- [ ] `az postgres flexible-server list-skus -l eastus2` lists version 18 for B1ms

**Dependencies:** None · **Files:** `tasks/todo.md` (records) · **Scope:** XS

---

### - [ ] C1: Bicep: Log Analytics, ACR, Key Vault, identities, budget

**Description:** Create `infra/main.bicep` and `infra/main.bicepparam` with the shared
services: Log Analytics workspace, ACR Basic (admin user off), Key Vault (RBAC), `id-apps` and
`id-deploy` with their role assignments and federated credential, your Key Vault Secrets User
role, and the $1 budget (or skip per C0).

**Acceptance criteria:**
- [ ] `az bicep build -f infra/main.bicep` has no errors or linter warnings.
- [ ] `what-if` lists only the expected resources; after `create` (you approve), a second `what-if` shows no changes.
- [ ] Every resource is tagged `app=health-agent`, `env=staging`.
- [ ] `id-deploy` has no role outside this resource group.

**Verification:**
- [ ] `az resource list -g rg-health-agent-staging -o table`
- [ ] `az role assignment list --assignee <id-deploy principal> --all -o table`

**Dependencies:** C0 · **Files:** `infra/main.bicep`, `infra/main.bicepparam` · **Scope:** M

---

### - [ ] C2: Bicep: PostgreSQL 18, firewall, Key Vault secrets

**Description:** Add the Flexible Server (B1ms, 32 GB, PG 18, no HA), database `health_agent`,
firewall rules (Azure services + your IP), and Key Vault secrets `db-admin-password` and
`db-connection` (with `SSL Mode=Require`).

**Acceptance criteria:**
- [ ] `create` (you approve, typing the password at the prompt) succeeds; re-run shows no changes.
- [ ] `psql` from your machine with `sslmode=require` connects; `select version()` shows 18.x.
- [ ] The password appears nowhere but Key Vault (not in git, the param file or the deployment history).

**Verification:**
- [ ] `az keyvault secret show --vault-name <vault> -n db-connection --query value -o tsv` returns a full connection string
- [ ] `az deployment group show ... --query properties.parameters` shows the password as SecureString, without its value

**Dependencies:** C1 · **Files:** `infra/main.bicep`, `infra/main.bicepparam` · **Scope:** S

---

## Checkpoint A: data layer in Azure
- [ ] C0–C2 criteria met; `what-if` clean
- [ ] Review with you

---

## Phase 2: App running in Azure

### - [ ] C3: First image push + Container Apps

**Description:** Push the 4 images from your machine to ACR, tagged with `git rev-parse HEAD`
(`az acr login`). Add to Bicep: the Container Apps environment (Log Analytics), `api` and
`portal` (internal ingress, target port 8080, `/health` probes), `web` (external ingress, port
3000), and the `migrate` job (manual trigger). All use `id-apps`, Key Vault secret references
for `ConnectionStrings__Default`, and min replicas 0. Then start the job by hand.

**Acceptance criteria:**
- [ ] `create` (you approve) succeeds; the `migrate` execution **Succeeded** and staging's `bills` has 4 rows.
- [ ] The `web` HTTPS URL shows the 4 seeded bills (after a cold start).
- [ ] `api` and `portal` have no external FQDN; requests to them from your machine fail.
- [ ] `portal` reaches `api` and `web` reaches `portal` by app name (or by the FQDN fallback in the plan).

**Verification:**
- [ ] `az containerapp job execution list -g ... -n migrate -o table`
- [ ] `curl https://<web-fqdn>` contains "Northgate Imaging"
- [ ] `az containerapp show -n api ... --query properties.configuration.ingress.external` → `false`

**Dependencies:** C2 · **Files:** `infra/main.bicep`, `infra/main.bicepparam` · **Scope:** M

---

## Checkpoint B: staging works, deployed by hand
- [ ] Spec criteria 1 and 3 pass
- [ ] Review with you

---

## Phase 3: Releases from CI

### - [ ] C4: GitHub `staging` environment + `deploy` job

**Description:** **(you)** In GitHub, create environment `staging` with yourself as required reviewer,
deployment branches/tags limited to `main` and `v*`, and 3 environment **variables**:
`AZURE_CLIENT_ID` (`id-deploy`), `AZURE_TENANT_ID`, `AZURE_SUBSCRIPTION_ID`. Add a `deploy` job
to `ci.yml`: `needs: stack`, `environment: staging`, `permissions: id-token: write, contents: read`,
`if:` tag or `main`. Steps: `azure/login@v3` → `az acr login` → build + push 4 images (SHA tag)
→ update and start the `migrate` job, wait for Succeeded → update `api`, `portal`, `web` → curl
the public URL with retries.

**Acceptance criteria:**
- [ ] Tag `v0.2.0` (pushes confirmed with you): `deploy` waits for your approval, then goes green; ACR has the SHA-tagged images.
- [ ] A manual run on a branch other than `main` skips `deploy`.
- [ ] `actionlint` clean.

**Verification:**
- [ ] Run history via the GitHub API; `az acr repository show-tags -n <acr> --repository webapi`

**Dependencies:** C3 · **Files:** `.github/workflows/ci.yml` · **Scope:** M

---

### - [ ] C5: Local run against staging, cost check, docs

**Description:** Run the spec's local-against-staging commands. Check Cost Management. Record
the operating commands (deploy infra, read the current `imageTag`, stop the DB, teardown) where
the spec's Commands section points.

**Acceptance criteria:**
- [ ] Local WebAPI with the Key Vault connection string returns staging's bills; a change made locally shows on the public site, then is reverted.
- [ ] Cost Management shows $0.00 beyond the free amounts and credit (re-checked after a week: criterion 9).
- [ ] `spec/SPEC-cloud.md` Commands match what actually worked.

**Verification:**
- [ ] `curl localhost:5200/bills` vs the public site
- [ ] **(you)** screenshot or reading of Cost Management → Cost analysis

**Dependencies:** C4 · **Files:** `spec/SPEC-cloud.md` · **Scope:** S

---

## Checkpoint C: cloud complete
- [ ] Spec criteria 1–7 and 9 pass
- [ ] Review with you

---

## Phase 4: Teardown drill

### - [ ] C6: Delete and rebuild

**Description:** With your go-ahead: `az group delete`, purge the soft-deleted Key Vault if its
name would collide, recreate from Bicep (C1–C3 commands), and run one release. Then you decide:
keep staging until the trial end date from C0, or delete it now.

**Acceptance criteria:**
- [ ] Rebuild + one release brings back the public dashboard (spec criterion 8).
- [ ] The final teardown date is written down (before the trial ends).

**Verification:**
- [ ] `az group exists -n rg-health-agent-staging` → `false` after delete; dashboard back after rebuild

**Dependencies:** Checkpoint C · **Files:** none (or Bicep fixes) · **Scope:** S
