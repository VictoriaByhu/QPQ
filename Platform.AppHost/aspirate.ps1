<#
.SYNOPSIS
    Kubernetes deployment of the AppHost with aspirate (Aspir8): generate, apply or destroy in one command.

.DESCRIPTION
    aspirate 9.x was written for Aspire 9; this script bridges the gaps with Aspire 13:
      1. Parameter values come from the AppHost user-secrets (the same values as a local run) and go to aspirate as -pa.
      2. The Aspire manifest is generated and prepared: the 'annotated.string' resources (URI-encoded passwords of
         mongo, redis and messaging), which aspirate does not support, are replaced by the plain parameter values
         (the script checks that those passwords are URI-safe).
      3. aspirate generate builds the images (tag lab10) and writes aspirate-output.
      4. aspirate protects only ConnectionStrings__* and MSSQL_SA_PASSWORD; every other sensitive value it would put
         into a ConfigMap (Jwt__SigningKey, *_PASSWORD, client secrets, URIs with passwords) is moved into a
         secretGenerator env file '.<resource>.extra.secrets', which is git-ignored, and the workload gets a secretRef.
      5. The Job that creates the QPQ_Swaps schema (k8s/swaps-db-init) is added to the root kustomization.
    apply creates the ConfigMap swaps-db-scripts from db/p1 (no copies of the SQL in the repo) and runs aspirate apply.
    The aspirate password is asked for every time and is never written anywhere.

.EXAMPLE
    cd Platform.AppHost; ./aspirate.ps1 generate
    ./aspirate.ps1 apply
    ./aspirate.ps1 destroy
#>
param(
    [Parameter(Mandatory)][ValidateSet('generate', 'apply', 'destroy')][string]$Action,
    [string]$OutputPath = 'aspirate-output',
    [string]$KubeContext = 'docker-desktop',
    [string]$ImageTag = 'lab10',
    # Reuse the images of an earlier generate; only the manifests are regenerated.
    [switch]$SkipBuild
)

$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$utf8 = New-Object System.Text.UTF8Encoding($false)

function Read-AspiratePassword {
    # Non-interactive runs may pass it in ASPIRATE_SECRET_PASSWORD; otherwise it is asked for and never stored.
    if ($env:ASPIRATE_SECRET_PASSWORD) { return $env:ASPIRATE_SECRET_PASSWORD }
    $secure = Read-Host -AsSecureString 'aspirate secret password'
    $ptr = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($secure)
    try { [Runtime.InteropServices.Marshal]::PtrToStringBSTR($ptr) }
    finally { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($ptr) }
}

function Get-AppHostParameters {
    $parameters = @{}
    foreach ($line in (dotnet user-secrets list --project . )) {
        if ($line -match '^Parameters:([^ ]+) = (.*)$') { $parameters[$Matches[1]] = $Matches[2] }
    }
    return $parameters
}

function New-PreparedManifest([hashtable]$parameters) {
    $raw = Join-Path $PSScriptRoot 'aspirate-manifest.json'
    $prepared = Join-Path $PSScriptRoot 'aspirate-manifest.k8s.json'
    dotnet run --project . -- --publisher manifest --output-path $raw | Out-Host
    if ($LASTEXITCODE -ne 0) { throw 'Generating the Aspire manifest failed.' }

    $json = [IO.File]::ReadAllText($raw)
    # The block's values contain braces ("{mongo-password.value}"), so it is matched as a list of "key": "value" pairs.
    $annotated = '"([\w-]+)-uri-encoded": \{\s*"type": "annotated\.string"(?:,\s*"[^"]+": "[^"]*")*\s*\},?\s*'
    foreach ($match in [regex]::Matches($json, $annotated)) {
        $name = $match.Groups[1].Value
        if ($parameters.ContainsKey($name) -and $parameters[$name] -notmatch '^[A-Za-z0-9._~-]+$') {
            throw "Parameter '$name' must be URI-safe (letters, digits, . _ ~ -), since its URI-encoded form is replaced by the plain value."
        }
        $json = $json.Replace($match.Value, '').Replace("{$name-uri-encoded.value}", "{$name.value}")
    }
    # aspirate HTML-escapes '&' in connection strings; SCRAM-SHA-256 is MongoDB's default mechanism anyway.
    $json = $json.Replace('&authMechanism=SCRAM-SHA-256', '')
    $json = [regex]::Replace($json, ',(\s*[}\]])', '$1')
    if ($json -match 'annotated\.string|-uri-encoded') { throw 'The manifest still contains annotated.string resources or references to them.' }
    $null = $json | ConvertFrom-Json
    [IO.File]::WriteAllText($prepared, $json, $utf8)
    return $prepared
}

# Keys aspirate leaves in ConfigMaps although they hold secrets.
$sensitive = '(?i)(password|_pass$|secret|signingkey|_uri$|connectionstring)'

function Protect-ConfigMapLiterals([string]$output) {
    foreach ($kustomization in Get-ChildItem $output -Recurse -Filter kustomization.yaml) {
        $dir = $kustomization.DirectoryName
        if ($dir -eq (Resolve-Path $output).Path) { continue }
        $name = Split-Path $dir -Leaf
        $text = [IO.File]::ReadAllText($kustomization.FullName)
        $moved = New-Object System.Collections.Generic.List[string]
        $kept = foreach ($line in ($text -split "`r?`n")) {
            $literal = [regex]::Match($line, '^\s+- ([^=\s]+)=(.*)$')
            if ($literal.Success -and $literal.Groups[1].Value -match $sensitive) {
                $moved.Add("$($literal.Groups[1].Value)=$($literal.Groups[2].Value)")
            }
            else { $line }
        }
        if ($moved.Count -eq 0) { continue }

        $secretFile = ".$name.extra.secrets"
        [IO.File]::WriteAllText((Join-Path $dir $secretFile), (($moved -join "`n") + "`n"), $utf8)
        $entry = "- name: $name-extra-secrets`n  envs:`n  - $secretFile"
        $text = ($kept -join "`n")
        $text = if ($text -match '(?m)^secretGenerator:') { $text -replace '(?m)^secretGenerator:', "secretGenerator:`n$entry" }
                else { $text.TrimEnd() + "`n`nsecretGenerator:`n$entry`n" }
        [IO.File]::WriteAllText($kustomization.FullName, $text, $utf8)

        foreach ($workload in Get-ChildItem $dir -Include deployment.yaml, statefulset.yaml -Recurse) {
            $yaml = [IO.File]::ReadAllText($workload.FullName)
            if ($yaml -match "$name-extra-secrets") { continue }
            $yaml = [regex]::Replace($yaml, "(?m)^(\s*)- configMapRef:\r?\n(\s*)name: $([regex]::Escape($name))-env\r?\n",
                { param($m) $m.Value + "$($m.Groups[1].Value)- secretRef:`n$($m.Groups[2].Value)name: $name-extra-secrets`n" })
            [IO.File]::WriteAllText($workload.FullName, $yaml, $utf8)
        }
        Write-Host "  ${name}: $($moved.Count) sensitive value(s) moved to $secretFile"
    }
}

function Add-SwapsSchemaJob([string]$output) {
    $root = Join-Path $output 'kustomization.yaml'
    $text = [IO.File]::ReadAllText($root)
    if ($text -notmatch 'swaps-db-init') {
        $text = $text -replace '(?m)^resources:', "resources:`n- ../k8s/swaps-db-init"
        [IO.File]::WriteAllText($root, $text, $utf8)
    }
}

switch ($Action) {
    'generate' {
        $parameters = Get-AppHostParameters
        $prepared = New-PreparedManifest $parameters
        $password = Read-AspiratePassword
        $aspirateArgs = @('generate', '--non-interactive', '-m', $prepared, '-o', $OutputPath,
                  '--secret-password', $password, '--include-dashboard', 'false',
                  '--image-pull-policy', 'IfNotPresent', '--container-image-tag', $ImageTag)
        foreach ($p in $parameters.GetEnumerator()) { $aspirateArgs += @('-pa', "$($p.Key)=$($p.Value)") }
        if ($SkipBuild) { $aspirateArgs += '--skip-build' }
        aspirate @aspirateArgs
        if ($LASTEXITCODE -ne 0) { throw 'aspirate generate failed.' }
        Protect-ConfigMapLiterals $OutputPath
        Add-SwapsSchemaJob $OutputPath
        Write-Host "Done. Check: git status -- $OutputPath (no secret files must be listed)."
    }
    'apply' {
        kubectl config use-context $KubeContext | Out-Host
        # Created directly from the files: piping YAML between native commands in Windows PowerShell re-encodes it
        # and would turn the Ukrainian seed text into '?'.
        kubectl delete configmap swaps-db-scripts --ignore-not-found | Out-Host
        kubectl create configmap swaps-db-scripts `
            --from-file=schema.sql=../db/p1/schema.sql `
            --from-file=procedures.sql=../db/p1/procedures.sql `
            --from-file=seed.sql=../db/p1/seed.sql | Out-Host
        $password = Read-AspiratePassword
        aspirate apply --non-interactive -i $OutputPath --secret-password $password --kube-context $KubeContext
        if ($LASTEXITCODE -ne 0) { throw 'aspirate apply failed.' }
    }
    'destroy' {
        aspirate destroy --non-interactive -i $OutputPath --kube-context $KubeContext
        kubectl delete configmap swaps-db-scripts --ignore-not-found | Out-Host
    }
}
