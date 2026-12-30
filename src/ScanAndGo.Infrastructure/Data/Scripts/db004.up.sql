ALTER TABLE Users
    ADD COLUMN IF NOT EXISTS FailedLoginAttempts INT NOT NULL DEFAULT 0 CHECK (FailedLoginAttempts >= 0),
    ADD COLUMN IF NOT EXISTS LockoutUntil TIMESTAMPTZ NULL,
    ADD COLUMN IF NOT EXISTS TokenVersion INT NOT NULL DEFAULT 1;

CREATE TABLE IF NOT EXISTS RefreshTokens (
    Id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    UserId UUID NOT NULL REFERENCES Users(Id) ON DELETE CASCADE,
    TokenHash VARCHAR(128) NOT NULL,
    FamilyId UUID NOT NULL,
    ExpiresAt TIMESTAMPTZ NOT NULL,
    RevokedAt TIMESTAMPTZ NULL,
    ReplacedByTokenHash VARCHAR(128) NULL,
    CreatedAt TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    CONSTRAINT uq_refresh_tokens_hash UNIQUE (TokenHash)
);

CREATE INDEX IF NOT EXISTS ix_refresh_tokens_user_active
    ON RefreshTokens (UserId, ExpiresAt)
    WHERE RevokedAt IS NULL;

CREATE INDEX IF NOT EXISTS ix_refresh_tokens_family
    ON RefreshTokens (FamilyId);

CREATE TABLE IF NOT EXISTS PasswordResetTokens (
    Id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    UserId UUID NOT NULL REFERENCES Users(Id) ON DELETE CASCADE,
    TokenHash VARCHAR(128) NOT NULL,
    ExpiresAt TIMESTAMPTZ NOT NULL,
    UsedAt TIMESTAMPTZ NULL,
    CreatedAt TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    CONSTRAINT uq_password_reset_tokens_hash UNIQUE (TokenHash)
);

CREATE INDEX IF NOT EXISTS ix_password_reset_tokens_user
    ON PasswordResetTokens (UserId);

CREATE TABLE IF NOT EXISTS PaymentWebhookEvents (
    EventId VARCHAR(128) PRIMARY KEY,
    Provider VARCHAR(32) NOT NULL,
    EventType VARCHAR(64) NOT NULL,
    PaymentReference VARCHAR(128) NULL,
    ProcessedAt TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

ALTER TABLE Orders
    DROP CONSTRAINT IF EXISTS orders_status_check;

ALTER TABLE Orders
    ADD CONSTRAINT orders_status_check CHECK (Status IN ('Pending', 'Completed', 'Cancelled', 'Refunded'));

ALTER TABLE Orders
    ADD COLUMN IF NOT EXISTS PaymentProvider VARCHAR(32) NULL,
    ADD COLUMN IF NOT EXISTS ProviderPaymentId VARCHAR(128) NULL,
    ADD COLUMN IF NOT EXISTS RefundReference VARCHAR(128) NULL,
    ADD COLUMN IF NOT EXISTS RefundedAt TIMESTAMPTZ NULL;

CREATE INDEX IF NOT EXISTS ix_orders_pending_expiry
    ON Orders (CreatedAt)
    WHERE Status = 'Pending';
