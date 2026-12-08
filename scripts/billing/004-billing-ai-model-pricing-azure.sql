-- =====================================================================================================
-- NexaCore billing — Phase 1.1 (004): VERIFIED Azure OpenAI model pricing.
--
-- Source: Azure Retail Prices API (https://prices.azure.com/api/retail/prices), queried 2026-12-05,
--         serviceName 'Foundry Models', productName 'Azure OpenAI', armRegionName 'centralus', USD, *glbl* (Global Standard) meters:
--   gpt-4o-mini 0718 : Inp-glbl 0.00015 /1K, cached Inp glbl 0.000075 /1K, Outp-glbl 0.0006 /1K  (effective 2025-12-01)
--   gpt 4.1 mini     : Inp glbl 0.0004 /1K,  cached Inp glbl 0.0001 /1K,   Outp glbl 0.0016 /1K   (effective 2025-11-01)
-- Retail list prices (no enterprise discount). Deployment names are NOT model names: rows are added per deployment
-- (from the Azure deployment inventory) and per base model (fallback when a product does not send the deployment).
-- NOT seeded (price not verified): gpt-5-mini 2025-08-07 standard Global (only "priority processing" meters were found),
-- ads-image-generator (deployment does not exist in any live account).
-- Normalization weights stay 1/1/1 (billable tokens = raw tokens, cached input counted once); any other weighting is a
-- commercial decision. Idempotent: inserts a version only if the same provider/model/deployment/effective_from is missing.
-- =====================================================================================================
SET XACT_ABORT ON;
BEGIN TRANSACTION;

IF NOT EXISTS (SELECT 1 FROM dbo.ai_model_pricing WHERE provider = N'azure-openai' AND model = N'gpt-4o-mini' AND ISNULL(deployment, N'') = N'' AND effective_from = '2025-12-01T00:00:00+00:00')
    INSERT INTO dbo.ai_model_pricing (provider, model, deployment, currency, input_price_per_million, output_price_per_million, cached_input_price_per_million,
        input_weight, output_weight, cached_input_weight, effective_from, effective_to, notes)
    VALUES (N'azure-openai', N'gpt-4o-mini', NULL, 'USD', 0.15, 0.60, 0.075, 1, 1, 1, '2025-12-01T00:00:00+00:00', NULL, N'gpt-4o-mini 2024-07-18, Global Standard; source Azure Retail Prices API 2026-12-05');
IF NOT EXISTS (SELECT 1 FROM dbo.ai_model_pricing WHERE provider = N'azure-openai' AND model = N'gpt-4o-mini' AND ISNULL(deployment, N'') = N'whatsapp-bot' AND effective_from = '2025-12-01T00:00:00+00:00')
    INSERT INTO dbo.ai_model_pricing (provider, model, deployment, currency, input_price_per_million, output_price_per_million, cached_input_price_per_million,
        input_weight, output_weight, cached_input_weight, effective_from, effective_to, notes)
    VALUES (N'azure-openai', N'gpt-4o-mini', N'whatsapp-bot', 'USD', 0.15, 0.60, 0.075, 1, 1, 1, '2025-12-01T00:00:00+00:00', NULL, N'nexa-open-ai/whatsapp-bot = gpt-4o-mini 2024-07-18, GlobalStandard, centralus; source Azure Retail Prices API 2026-12-05');
IF NOT EXISTS (SELECT 1 FROM dbo.ai_model_pricing WHERE provider = N'azure-openai' AND model = N'gpt-4.1-mini' AND ISNULL(deployment, N'') = N'' AND effective_from = '2025-11-01T00:00:00+00:00')
    INSERT INTO dbo.ai_model_pricing (provider, model, deployment, currency, input_price_per_million, output_price_per_million, cached_input_price_per_million,
        input_weight, output_weight, cached_input_weight, effective_from, effective_to, notes)
    VALUES (N'azure-openai', N'gpt-4.1-mini', NULL, 'USD', 0.40, 1.60, 0.10, 1, 1, 1, '2025-11-01T00:00:00+00:00', NULL, N'gpt-4.1-mini 2025-04-14, Global Standard; source Azure Retail Prices API 2026-12-05');
IF NOT EXISTS (SELECT 1 FROM dbo.ai_model_pricing WHERE provider = N'azure-openai' AND model = N'gpt-4.1-mini' AND ISNULL(deployment, N'') = N'doc-analyzer' AND effective_from = '2025-11-01T00:00:00+00:00')
    INSERT INTO dbo.ai_model_pricing (provider, model, deployment, currency, input_price_per_million, output_price_per_million, cached_input_price_per_million,
        input_weight, output_weight, cached_input_weight, effective_from, effective_to, notes)
    VALUES (N'azure-openai', N'gpt-4.1-mini', N'doc-analyzer', 'USD', 0.40, 1.60, 0.10, 1, 1, 1, '2025-11-01T00:00:00+00:00', NULL, N'nexa-open-ai/doc-analyzer = gpt-4.1-mini 2025-04-14, GlobalStandard, centralus; source Azure Retail Prices API 2026-12-05');

COMMIT TRANSACTION;
GO
