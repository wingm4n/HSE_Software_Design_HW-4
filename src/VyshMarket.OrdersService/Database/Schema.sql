CREATE TABLE IF NOT EXISTS orders (
    id UUID PRIMARY KEY,
    user_id UUID NOT NULL,
    amount NUMERIC(18,2) NOT NULL CHECK (amount > 0),
    description VARCHAR(500) NOT NULL,
    status TEXT NOT NULL CHECK (status IN ('NEW','FINISHED','CANCELLED')),
    created_at TIMESTAMPTZ NOT NULL DEFAULT now(),
    idempotency_key VARCHAR(100),
    UNIQUE(user_id, idempotency_key)
);
CREATE INDEX IF NOT EXISTS orders_by_user ON orders(user_id, created_at DESC);
