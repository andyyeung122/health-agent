# Spec: cloud — V1

Status: APPROVED 2026-11-30, PARKED (built last, after `agent`; needs a delta for the resources of identity, bills, savings-finder and agent first, plus payments if it is built by then)

Owed to that delta by `bills`: a storage account with a private container (no public blob access, no SAS links), reached through the
managed identity instead of `BillFiles:ConnectionString`; `Bills:DemoControls` left off; Defender for Storage for uploaded files; and
criterion 2's "4 seeded bills" becomes "sign up, upload a bill, see it", since nothing is seeded any more.
Module id: `cloud` (see [capability-map.md](capability-map.md)) · Depends on: `delivery` (implemented); built last

## Objective

Run the app in Azure as a **staging** environment, deployed by the existing CI workflow, and
let you point a local run at the same staging database.

User stories:
- As a developer, I push tag `v0.2.0`. CI builds and tests as today, then pushes the images
  to Azure, runs the migrations, and rolls out the new version. A public HTTPS URL shows the dashboard.
- As a developer, I run WebAPI on my machine against the **staging** database (connection
  string pulled from Key Vault, never saved to disk) to test against shared data.
- As the account owner, I get an email before spending passes a budget I set.

```
Internet ──HTTPS──► web (Container App, public ingress)
                     │ BFF_URL=http://portal
                     ▼
                    portal (Container App, internal only)
                     │ Api__BaseUrl=http://api
                     ▼
                    api (Container App, internal only) ──TLS──► PostgreSQL Flexible Server
                    migrate (Container Apps Job, run by CI) ──TLS──┘        ▲
                                                                          │ TLS, firewall: your IP
                    your laptop: dotnet run WebAPI ───────────────────────┘
```

The topology mirrors `compose.yaml`: only `web` is reachable from outside, and each service
finds the next by name.

## Tech Stack

| Concern | Choice |
|---|---|
| Region / layout | East US 2, one resource group `rg-health-agent-staging`, every resource tagged `app=health-agent`, `env=staging` |
| Infrastructure as code | **Bicep** in `infra/`, deployed by hand with the Azure CLI (`az deployment group create`), previewed first with `what-if` |
| Images | **Azure Container Registry**, Basic tier. CI pushes `webapi`, `webapi-migrator`, `healthportal`, `web`, each tagged with the **git commit SHA** (never `latest`) |
| Compute | **Azure Container Apps** (Consumption plan, **min replicas 0**: scale to zero when idle, ~10–20 s cold start) in one Container Apps environment, plus a Log Analytics workspace for logs. `migrate` is a **Container Apps Job** (manual trigger) |
| Database | **Azure Database for PostgreSQL Flexible Server**, Burstable **B1ms**, 32 GB storage, no high availability, **PostgreSQL 18**, the same major version as local, Compose and CI (Azure manages the minor version) |
| Secrets | **Azure Key Vault** (RBAC mode) holds the DB admin password and the connection string. Container Apps read it through a **user-assigned managed identity**, as does `migrate`. |
| CI → Azure sign-in | **OIDC**: a second user-assigned managed identity with a federated credential for this repo's `staging` GitHub environment. `azure/login@v3`; no client secret anywhere |
| Cost guardrail | An Azure **budget** of **$1/month** on the resource group, emailing you at 50 % and 100 %, so any real spend is noticed within a day |
| Tooling | Azure CLI (`winget install Microsoft.AzureCLI`) with its built-in Bicep |

Cost goal: **$0**. Staging lives inside the Azure free trial (30 days or the $200 credit,
whichever ends first) and is deleted with `az group delete` before the trial ends; the trial is
not upgraded to pay-as-you-go. Everything is chosen to sit inside free amounts (Container Apps
scaled to zero, B1ms, ACR covered by the free account, Key Vault and Log Analytics at
fractions of a cent), and the budget alert catches anything that doesn't.

## Commands

```bash
# one-time: tools and sign-in
winget install Microsoft.AzureCLI
az login
az account show --query "{sub:name, id:id}"            # confirm the subscription

# infrastructure (by hand; CI never changes infrastructure)
az group create -n rg-health-agent-staging -l eastus2
az deployment group what-if  -g rg-health-agent-staging -f infra/main.bicep -p infra/main.bicepparam
az deployment group create   -g rg-health-agent-staging -f infra/main.bicep -p infra/main.bicepparam
#   (prompts for the DB admin password; it goes straight into Key Vault)

# release (CI does this on a v* tag or Run workflow; never on an ordinary push)
git tag -a v0.2.0 -m "..." && git push origin v0.2.0

# local run against the STAGING database (your IP must be in the DB firewall)
az postgres flexible-server firewall-rule create -g rg-health-agent-staging -n <server> \
  --rule-name dev-<you> --start-ip-address <your-ip> --end-ip-address <your-ip>
$env:ConnectionStrings__Default = az keyvault secret show --vault-name <vault> -n db-connection --query value -o tsv
dotnet run --project ApplicationServer/WebAPI/WebAPI     # now reads/writes staging data

# cost control
az postgres flexible-server stop -g rg-health-agent-staging -n <server>   # pause compute (auto-restarts after 7 days)
az group delete -n rg-health-agent-staging                                 # remove everything (ask first)
```

## Project Structure

```
infra/main.bicep          → all staging resources (registry, Key Vault, identities, DB,
                            Container Apps environment, 3 apps, migrate job, budget)
infra/main.bicepparam     → staging parameter values (names, region, SKUs; no secrets)
.github/workflows/ci.yml  → gains a `deploy` job after `stack`
spec/SPEC-cloud.md        → this file
```

## Code Style

Bicep, one resource per block, names derived from a single prefix, secrets only as `@secure()`
parameters or Key Vault references:

```bicep
@secure()
param dbAdminPassword string

resource dbPassword 'Microsoft.KeyVault/vaults/secrets@2024-11-01' = {
  parent: vault
  name: 'db-admin-password'
  properties: { value: dbAdminPassword }
}
```

Workflow steps stay one command each, with `name:` only where the command doesn't explain itself.

## Testing Strategy

There is no new application code, so no new unit tests. Verification is:
- **Before applying:** `az bicep build` (compile + linter) and `what-if`, reviewed before every `create`.
- **Idempotence:** running the same deployment twice changes nothing the second time.
- **After a release:** CI's `deploy` job ends with a smoke test: `curl` the public URL and
  require "Northgate Imaging", the same check as `stack`.
- **Isolation checks:** `api` and `portal` must not answer from the internet.
- Existing tests stay the gate: `deploy` runs only after `dotnet`, `web` and `stack` pass.

## Boundaries

- **Always:** change infrastructure only through `infra/` + `what-if` first; tag every resource;
  give each identity the narrowest role (CI: push to ACR, update the apps and job in this
  resource group, and nothing else); tag images by commit SHA; run migrations **before** the
  new API revision; keep `api`/`portal` internal.
- **Ask first:** every `az deployment group create`; anything that adds cost (SKU changes,
  new resources, min replicas > 0); adding GitHub environments/variables; adding a firewall
  rule other than your own IP; `az group delete`; changing the DB password.
- **Never:** put a password or connection string in the repo, a Bicep parameter file, GitHub
  secrets or logs; give CI Owner/Contributor on the subscription; open the DB firewall to the
  whole internet; deploy from a branch other than `main` or a `v*` tag; store real patient data
  in staging (fictional seed data only; real health data needs the HIPAA work in Deferred).

## Success Criteria

1. From an empty resource group, `what-if` then `create` succeeds; a second `create` reports no changes.
2. Pushing tag `v0.2.0` runs `dotnet`, `web`, `stack`, then `deploy` waits for your approval
   and, once approved, goes green. ACR holds the
   4 images tagged with that commit's SHA, the `migrate` job execution **Succeeded**, and the
   public `web` URL (HTTPS) shows the 4 seeded bills.
3. `api` and `portal` have no public endpoint: requests to them from the internet fail.
4. A run whose tests fail never reaches `deploy`, and a manual run on any branch other than `main` doesn't deploy.
5. Your local WebAPI, given the connection string from Key Vault (firewall allows your IP), returns
   staging's bills at `http://localhost:5200/bills`. Changing a row locally shows on the public site.
6. No secret is in git or GitHub. GitHub holds only 3 non-secret **variables** (client id, tenant id,
   subscription id) in its `staging` environment; the connection string exists only in Key Vault.
7. The $1 budget exists on the resource group. (If Azure doesn't offer budgets on a free-trial
   subscription, this becomes a weekly Cost Management check instead, noted in the plan.)
8. `az group delete` removes everything, and criterion 1 + one release rebuilds it.
9. After a week of light use, Cost Management shows **$0.00** charged beyond free amounts / credit.

## Changes to delivery

- `ci.yml` gains a `deploy` job: `needs: stack`, `environment: staging` (required reviewer: you), `permissions: id-token: write`
  for that job only. It runs only for `v*` tags and for manual runs on `main`. Other jobs are unchanged.
- The workflow still never runs on ordinary pushes.

## Out of Scope (Deferred)

- Production environment and promoting releases staging → production: one environment while learning.
- Infrastructure changes from CI (Bicep in the pipeline): needs broader permissions; by hand for now.
- Private networking (VNet integration, private endpoints for DB/Key Vault/ACR): costs more and adds complexity; firewall + TLS + passwords for V1.
- Entra ID authentication to PostgreSQL (passwordless): pairs naturally with `identity`.
- Custom domain and managed certificate: the default `*.azurecontainerapps.io` HTTPS URL is enough.
- Azure DevOps Pipelines version of the deploy → later, for practice (capability map).
- Blue/green or canary releases with Container Apps revisions; automatic rollback.
- Application Insights / OpenTelemetry → its own observability work.
- HIPAA compliance (BAA, audit logging) before any real patient data.

## Open Questions

None.

## Decisions

1. **Deploys are approved by hand:** the GitHub `staging` environment has you as its required
   reviewer, so the `deploy` job waits for your approval after `dotnet`, `web` and `stack` pass.
2. **PostgreSQL 18 everywhere** (local, Compose, CI, staging) for dev/prod parity. PG 18 has been
   generally available on Flexible Server since November 2025; East US 2 availability is confirmed
   with `az postgres flexible-server list-skus -l eastus2` before the first deploy.
3. **$0 goal, trial only:** staging runs within the 30-day free trial and is deleted before it
   ends; no pay-as-you-go upgrade. Budget alert at $1/month.
4. **Scale to zero:** every Container App has min replicas 0; a cold start on the first visit is accepted.
5. **ACR stays** (Basic): you confirmed the free account covers it. The budget alert is the check.
