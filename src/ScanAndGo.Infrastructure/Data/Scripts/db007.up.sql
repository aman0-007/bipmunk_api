-- A short number for each order, because a pass sent by sound has no room for a UUID.
ALTER TABLE Orders ADD COLUMN IF NOT EXISTS PassNumber BIGINT GENERATED ALWAYS AS IDENTITY;
ALTER TABLE Orders ADD CONSTRAINT uq_orders_pass_number UNIQUE (PassNumber);
