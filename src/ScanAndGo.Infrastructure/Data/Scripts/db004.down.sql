DROP INDEX IF EXISTS ix_orders_pending_expiry;

UPDATE Orders
SET Status = 'Cancelled'
WHERE Status = 'Refunded';

ALTER TABLE Orders
    DROP COLUMN IF EXISTS RefundedAt,
    DROP COLUMN IF EXISTS RefundReference,
    DROP COLUMN IF EXISTS ProviderPaymentId,
    DROP COLUMN IF EXISTS PaymentProvider;

ALTER TABLE Orders
    DROP CONSTRAINT IF EXISTS orders_status_check;

ALTER TABLE Orders
    ADD CONSTRAINT orders_status_check CHECK (Status IN ('Pending', 'Completed', 'Cancelled'));

DROP TABLE IF EXISTS PaymentWebhookEvents;

DROP INDEX IF EXISTS ix_password_reset_tokens_user;
DROP TABLE IF EXISTS PasswordResetTokens;

DROP INDEX IF EXISTS ix_refresh_tokens_family;
DROP INDEX IF EXISTS ix_refresh_tokens_user_active;
DROP TABLE IF EXISTS RefreshTokens;

ALTER TABLE Users
    DROP COLUMN IF EXISTS TokenVersion,
    DROP COLUMN IF EXISTS LockoutUntil,
    DROP COLUMN IF EXISTS FailedLoginAttempts;
