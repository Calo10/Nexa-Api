# Historical credential rotation plan (Nexa-Document-Function)

**Status: plan only. Immediate coordinated rotation is REQUIRED (see §6).** Nothing was rotated, no git history was rewritten and no production setting was touched. No secret value appears in this document.

## 1. What is exposed

`DocumentService.Functions/appsettings.json` is tracked in the repository since the initial commit (`f97bee2`) and still carries, in the working tree and in history:

| Secret | Where it lives | Used by |
|---|---|---|
| Azure Storage account key (inside `DocumentService:StorageConnectionString`) | storage account `nexastorageaccounts` | Document Function blobs and tables |
| Azure OpenAI API key (`DocumentService:AzureOpenAiApiKey`) | Azure OpenAI resource `nexa-open-ai` | Document analysis |

The repository is hosted on GitHub; treat both keys as exposed to anyone with read access to the repository or any clone or fork. Rotation is the only real remedy: rewriting history does not invalidate clones and is not authorized.

## 2. Blast radius to check before rotating (read-only)

1. Which apps read each secret: Document Function dev and prod; any other app configured with the same storage account or OpenAI key (search app settings of every Function and App Service for the storage account name and the OpenAI endpoint; compare by key suffix only, never print values).
2. Whether dev and prod share the storage account and the OpenAI resource (the resource group is shared, so assume yes until proven otherwise).
3. Activity-log and OpenAI usage anomalies since the first commit date (unexpected callers, regions or volume).

## 3. Rotation procedure (needs explicit owner authorization; production affected)

1. Move every consumer to Key Vault references or app settings first (no key in code or in `appsettings.json`). Replace the file's secret values with empty placeholders in a normal commit (no history rewrite).
2. Storage: regenerate the **secondary** key, switch every consumer to it, verify blobs and tables, then regenerate the **primary** key. Prefer managed identity with data-plane roles where the SDK allows it.
3. Azure OpenAI: create the second key (regenerate key 2), switch consumers, verify an analysis call, then regenerate key 1.
4. Verify Document Function dev and prod health, one analysis call, one blob read.
5. Confirm the old values no longer authenticate (a 401/403 against each service).
6. Record date and operator in the operations log (not the values).

## 4. Safeguards afterwards

* Secret scanning and push protection on the repository (GitHub secret scanning is already able to detect storage and OpenAI keys).
* A pre-commit or CI check that rejects connection strings and `AccountKey=` / `api-key` patterns.
* `appsettings.json` keeps only non-secret defaults; secrets come from Key Vault or app settings.

## 5. Gate

This is production gate **T2**. Dev rotation may be rehearsed first only with explicit authorization, because dev and prod can share the same resources.

## 6. Additional accidental exposure on 2026-12-09

During Phase 9.1.B the historical values of this file were printed once to a terminal while the repository file was being inspected. They were already present in git history; treat both credentials as **compromised**. The values are not reproduced in any report, terminal capture, screenshot or document.

The detailed assessment (whether the credentials remain valid, which applications and environments depend on them, the exact replacement configuration and the app-by-app sequence) is **deliberately not stored in this repository**, because the repository is public and that detail would help an attacker. It was delivered privately to the owner. In summary:

* the assessment was done read-only, by comparing values without printing them;
* **rotation is required and was not performed**: it affects shared and production settings, which need explicit owner authorization, and development cannot be rotated in isolation when development and production share the same credentials;
* the general sequence of §3 applies (regenerate the secondary key, move every consumer to it, restart, validate, regenerate the primary key, confirm the old value is rejected, then move the replacement to Key Vault references).

**Related configuration finding (not a credential):** `AI__AzureOpenAI__Endpoint` is still the placeholder `https://your-resource.openai.azure.com` in `leadsphere-api-prod`, and the configured deployment does not exist in the resource. In development this was the root cause of `config_validation_unavailable` and was corrected there only (endpoint, deployment, metering map). Production should receive the same change in a maintenance window.
