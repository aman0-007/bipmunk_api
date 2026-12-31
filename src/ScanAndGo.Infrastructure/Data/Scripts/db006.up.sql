-- Barcodes are unique per store, so several stores can sell the same product.
ALTER TABLE Products DROP CONSTRAINT IF EXISTS uq_products_barcode;
ALTER TABLE Products ADD CONSTRAINT uq_products_store_barcode UNIQUE (StoreId, Barcode);

-- Staff may verify exit passes without full admin rights.
ALTER TABLE Users DROP CONSTRAINT IF EXISTS users_role_check;
ALTER TABLE Users ADD CONSTRAINT users_role_check CHECK (Role IN ('Admin', 'Staff', 'Shopper'));

-- Support DataRetentionService deletes.
CREATE INDEX IF NOT EXISTS ix_refresh_tokens_expires ON RefreshTokens (ExpiresAt);
CREATE INDEX IF NOT EXISTS ix_password_reset_tokens_expires ON PasswordResetTokens (ExpiresAt);
CREATE INDEX IF NOT EXISTS ix_payment_webhook_events_processed ON PaymentWebhookEvents (ProcessedAt);
