-- 002: Store money as integer cents, enforce Categories FK with ON DELETE SET NULL,
--      normalise Date to yyyy-MM-dd and ImportedAt to ISO 8601 UTC ('Z'), index Date.
--
-- SQLite cannot alter column types or foreign keys in place, so Transactions is rebuilt
-- (https://www.sqlite.org/lang_altertable.html#otheralter). The migration runner wraps this
-- file in a transaction with foreign_keys OFF and runs PRAGMA foreign_key_check before commit.

CREATE TABLE Transactions_new (
    Id INTEGER PRIMARY KEY AUTOINCREMENT,
    Date TEXT NOT NULL CHECK (Date GLOB '[0-9][0-9][0-9][0-9]-[0-9][0-9]-[0-9][0-9]'),
    Description TEXT NOT NULL,
    AmountCents INTEGER NOT NULL,
    Type TEXT NOT NULL,
    CategoryId INTEGER,
    Notes TEXT,
    ImportedAt TEXT NOT NULL,
    FOREIGN KEY (CategoryId) REFERENCES Categories(Id) ON DELETE SET NULL
);

INSERT INTO Transactions_new (Id, Date, Description, AmountCents, Type, CategoryId, Notes, ImportedAt)
SELECT
    Id,
    -- Old values look like '2024-01-15 00:00:00'; keep the date part only.
    substr(Date, 1, 10),
    Description,
    -- REAL -> cents. ROUND fixes binary float error (19.99 is stored as 19.98999...),
    -- rounding half away from zero, the same as the C# side.
    CAST(ROUND(Amount * 100) AS INTEGER),
    Type,
    -- Category ids orphaned while the FK was unenforced become NULL (uncategorised).
    CASE WHEN CategoryId IN (SELECT Id FROM Categories) THEN CategoryId END,
    Notes,
    -- Old values look like '2026-07-07 17:29:57.8847887' (or no fraction at all) and were
    -- written from UtcNow. Truncate to milliseconds, like the C# 'fff' format; strftime would
    -- round instead, which can even roll over to the next day. Anything unrecognised becomes
    -- NULL, which fails the NOT NULL constraint and rolls the migration back.
    CASE
        WHEN ImportedAt GLOB '[0-9][0-9][0-9][0-9]-[0-9][0-9]-[0-9][0-9] [0-9][0-9]:[0-9][0-9]:[0-9][0-9]*'
         AND strftime('%s', ImportedAt) IS NOT NULL
        THEN substr(ImportedAt, 1, 10) || 'T' || substr(ImportedAt, 12, 8) || '.'
             || substr(CASE WHEN substr(ImportedAt, 20, 1) = '.' THEN substr(ImportedAt, 21) ELSE '' END || '000', 1, 3)
             || 'Z'
    END
FROM Transactions;

-- Keep the AUTOINCREMENT high-water mark so ids of deleted rows are never reused.
UPDATE sqlite_sequence
SET seq = MAX(seq, (SELECT seq FROM sqlite_sequence WHERE name = 'Transactions'))
WHERE name = 'Transactions_new'
  AND EXISTS (SELECT 1 FROM sqlite_sequence WHERE name = 'Transactions');

INSERT INTO sqlite_sequence (name, seq)
SELECT 'Transactions_new', seq FROM sqlite_sequence
WHERE name = 'Transactions'
  AND NOT EXISTS (SELECT 1 FROM sqlite_sequence WHERE name = 'Transactions_new');

DROP TABLE Transactions;
ALTER TABLE Transactions_new RENAME TO Transactions;

CREATE INDEX IX_Transactions_Date ON Transactions(Date);
