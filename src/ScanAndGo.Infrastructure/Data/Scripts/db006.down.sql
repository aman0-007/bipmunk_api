DROP INDEX IF EXISTS ix_payment_webhook_events_processed;
DROP INDEX IF EXISTS ix_password_reset_tokens_expires;
DROP INDEX IF EXISTS ix_refresh_tokens_expires;

-- Staff did not exist before db006; return those accounts to the least-privileged role.
UPDATE Users SET Role = 'Shopper', TokenVersion = TokenVersion + 1 WHERE Role = 'Staff';
ALTER TABLE Users DROP CONSTRAINT IF EXISTS users_role_check;
ALTER TABLE Users ADD CONSTRAINT users_role_check CHECK (Role IN ('Admin', 'Shopper'));

-- Fails, changing nothing, if two stores already share a barcode; resolve those rows first.
ALTER TABLE Products DROP CONSTRAINT IF EXISTS uq_products_store_barcode;
ALTER TABLE Products ADD CONSTRAINT uq_products_barcode UNIQUE (Barcode);
