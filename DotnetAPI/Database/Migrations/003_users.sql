-- 003: Users table for ASP.NET Core Identity, read and written by the Dapper user store.
--
-- The email doubles as the Identity "user name", so there is no separate UserName column.
-- Passwords are never stored: PasswordHash holds Identity's salted PBKDF2 hash.

CREATE TABLE Users (
    Id                INTEGER PRIMARY KEY AUTOINCREMENT,
    Email             TEXT    NOT NULL,
    -- Upper-cased copy made by Identity, so lookups and uniqueness ignore case.
    NormalizedEmail   TEXT    NOT NULL,
    EmailConfirmed    INTEGER NOT NULL DEFAULT 0 CHECK (EmailConfirmed IN (0, 1)),
    PasswordHash      TEXT    NOT NULL,
    -- Changes whenever credentials change; existing sign-in cookies are rejected after that.
    SecurityStamp     TEXT    NOT NULL,
    -- Changes on every update; used to detect two edits to the same user overwriting each other.
    ConcurrencyStamp  TEXT    NOT NULL,
    LockoutEnabled    INTEGER NOT NULL DEFAULT 1 CHECK (LockoutEnabled IN (0, 1)),
    -- ISO 8601 UTC ('Z'); NULL means not locked out.
    LockoutEnd        TEXT,
    AccessFailedCount INTEGER NOT NULL DEFAULT 0,
    CreatedAt         TEXT    NOT NULL
);

CREATE UNIQUE INDEX UX_Users_NormalizedEmail ON Users(NormalizedEmail);
