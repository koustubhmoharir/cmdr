#!/usr/bin/env pwsh
# Creates the databases that dbx's integration tests use: database dbx_tests owned by login dbx_test, on a PostgreSQL
# server and on a SQL Server. Run it once, by hand, with administrator credentials (it asks for them; they are not
# stored). Works on Windows and Linux (PowerShell 7).
#
# The generated dbx_test passwords are written to files in the secrets folder, where the tests read them:
#
#   <secrets folder>/POSTGRES_PASSWORD
#   <secrets folder>/SQLSERVER_PASSWORD
#
# The secrets folder is $env:DBX_TEST_SECRETS_DIR, or by default %USERPROFILE%\secrets\dbx_tests on Windows and
# /srv/devshare/config/secrets/dbx_tests on Linux.
#
# Running it again is safe: an existing password file is reused, an existing login gets that password again, and an
# existing database is kept as it is.
#
#   ./create-test-databases.ps1                      both servers
#   ./create-test-databases.ps1 -Skip postgres       only SQL Server
#   ./create-test-databases.ps1 -Skip sqlserver      only PostgreSQL
#
# Needs psql and sqlcmd on PATH.
param(
    [string]$PostgresHost = $(if ($env:DBX_TEST_PG_HOST) { $env:DBX_TEST_PG_HOST } else { 'postgres' }),
    [int]$PostgresPort = $(if ($env:DBX_TEST_PG_PORT) { [int]$env:DBX_TEST_PG_PORT } else { 5432 }),
    [string]$PostgresAdmin = $(if ($env:DBX_TEST_PG_ADMIN) { $env:DBX_TEST_PG_ADMIN } else { 'postgres' }),
    [string]$SqlServerHost = $(if ($env:DBX_TEST_MSSQL_HOST) { $env:DBX_TEST_MSSQL_HOST } else { 'sqlserver' }),
    [string]$SqlServerAdmin = $(if ($env:DBX_TEST_MSSQL_ADMIN) { $env:DBX_TEST_MSSQL_ADMIN } else { 'sa' }),
    [ValidateSet('', 'postgres', 'sqlserver')]
    [string]$Skip = '',
    [string]$SecretsDir = $env:DBX_TEST_SECRETS_DIR
)

$ErrorActionPreference = 'Stop'

if (-not $SecretsDir) {
    $SecretsDir = if ($IsWindows) { Join-Path $HOME 'secrets/dbx_tests' } else { '/srv/devshare/config/secrets/dbx_tests' }
}
New-Item -ItemType Directory -Force -Path $SecretsDir | Out-Null

# Reads the password file, or creates it with a new random password of letters and digits (so that it needs no quoting
# in SQL or in a connection string). On Linux the file is readable by its owner and group only.
function Get-TestPassword([string]$name) {
    $file = Join-Path $SecretsDir $name
    if ((Test-Path $file) -and (Get-Item $file).Length -gt 0) {
        return (Get-Content -Raw $file).Trim()
    }
    $alphabet = 'ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789'
    $chars = 1..24 | ForEach-Object { $alphabet[[System.Security.Cryptography.RandomNumberGenerator]::GetInt32($alphabet.Length)] }
    $password = -join $chars
    New-Item -ItemType File -Force -Path $file | Out-Null
    if (-not $IsWindows) {
        chmod 660 $file
    }
    Set-Content -Path $file -Value $password -NoNewline
    return $password
}

# Asks for a password without echoing it.
function Read-AdminPassword([string]$prompt) {
    $secure = Read-Host -Prompt $prompt -AsSecureString
    return [System.Net.NetworkCredential]::new('', $secure).Password
}

function Assert-Tool([string]$name) {
    if (-not (Get-Command $name -ErrorAction SilentlyContinue)) {
        throw "$name was not found on PATH."
    }
}

if ($Skip -ne 'postgres') {
    Assert-Tool psql
    $pgPassword = Get-TestPassword 'POSTGRES_PASSWORD'
    $env:PGPASSWORD = Read-AdminPassword "Password of PostgreSQL user $PostgresAdmin on $PostgresHost"
    try {
        # The SQL goes through stdin, so the new password is not on a command line.
        $sql = @"
DO `$`$
BEGIN
  IF EXISTS (SELECT FROM pg_roles WHERE rolname = 'dbx_test') THEN
    ALTER ROLE dbx_test WITH LOGIN PASSWORD '$pgPassword';
  ELSE
    CREATE ROLE dbx_test WITH LOGIN PASSWORD '$pgPassword';
  END IF;
END
`$`$;
SELECT 'CREATE DATABASE dbx_tests OWNER dbx_test'
WHERE NOT EXISTS (SELECT FROM pg_database WHERE datname = 'dbx_tests') \gexec
"@
        $sql | psql -h $PostgresHost -p $PostgresPort -U $PostgresAdmin -d postgres -v ON_ERROR_STOP=1 -q
        if ($LASTEXITCODE -ne 0) { throw "PostgreSQL setup failed (psql exit code $LASTEXITCODE)." }
    }
    finally {
        Remove-Item Env:PGPASSWORD -ErrorAction SilentlyContinue
    }
    Write-Host "PostgreSQL: database dbx_tests and login dbx_test are ready on $PostgresHost."
}

if ($Skip -ne 'sqlserver') {
    Assert-Tool sqlcmd
    $mssqlPassword = Get-TestPassword 'SQLSERVER_PASSWORD'
    $env:SQLCMDPASSWORD = Read-AdminPassword "Password of SQL Server login $SqlServerAdmin on $SqlServerHost"
    try {
        $sql = @"
SET NOCOUNT ON;
IF EXISTS (SELECT * FROM sys.server_principals WHERE name = N'dbx_test')
    ALTER LOGIN dbx_test WITH PASSWORD = N'$mssqlPassword', CHECK_POLICY = OFF;
ELSE
    CREATE LOGIN dbx_test WITH PASSWORD = N'$mssqlPassword', CHECK_POLICY = OFF;
IF DB_ID(N'dbx_tests') IS NULL
    CREATE DATABASE dbx_tests;
GO
USE dbx_tests;
IF NOT EXISTS (SELECT * FROM sys.database_principals WHERE name = N'dbx_test')
    CREATE USER dbx_test FOR LOGIN dbx_test;
ALTER ROLE db_owner ADD MEMBER dbx_test;
GO
"@
        # -C trusts the server certificate (test servers use self-signed ones); -b stops at the first error.
        $sql | sqlcmd -S $SqlServerHost -U $SqlServerAdmin -C -b
        if ($LASTEXITCODE -ne 0) { throw "SQL Server setup failed (sqlcmd exit code $LASTEXITCODE)." }
    }
    finally {
        Remove-Item Env:SQLCMDPASSWORD -ErrorAction SilentlyContinue
    }
    Write-Host "SQL Server: database dbx_tests and login dbx_test are ready on $SqlServerHost."
}

Write-Host "Passwords are in $SecretsDir."
