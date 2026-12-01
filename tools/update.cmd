@setlocal
@rem (PowerShell 7's module path, inherited when this is run from it, hides Windows PowerShell's own modules)
@set "PSModulePath="
@powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0update.ps1" %*
