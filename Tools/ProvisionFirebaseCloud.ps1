$ErrorActionPreference = "Continue"

Write-Host "=== SCORCHED FIREBASE CLOUD PROVISIONING ===" -ForegroundColor Cyan

# 1. Verify login
$loginOut = & npx.cmd -y firebase-tools login:list 2>&1 | Out-String
Write-Host "Login status: $loginOut"
if ($loginOut -match "No authorized accounts") {
    Write-Error "Firebase CLI is not logged in yet. Complete the browser OAuth flow first."
    exit 1
}

# 2. List existing projects or create a new one
$projJsonRaw = & npx.cmd -y firebase-tools projects:list --json 2>$null | Out-String
$projData = $null
try { $projData = $projJsonRaw | ConvertFrom-Json } catch {}

$projectId = $null
if ($projData -and $projData.result) {
    foreach ($p in $projData.result) {
        if ($p.projectId -match "scorched") {
            $projectId = $p.projectId
            Write-Host "Found existing SCORCHED project: $projectId" -ForegroundColor Green
            break
        }
    }
}

if (-not $projectId) {
    $rand = Get-Random -Minimum 1000 -Maximum 9999
    $candidateId = "scorched-survival-$rand"
    Write-Host "Creating new Firebase project: $candidateId ..." -ForegroundColor Yellow
    $createOut = & npx.cmd -y firebase-tools projects:create $candidateId --display-name "SCORCHED Survival Online" --json 2>&1 | Out-String
    Write-Host $createOut
    if ($LASTEXITCODE -eq 0) {
        $projectId = $candidateId
    } elseif ($projData -and $projData.result -and $projData.result.Count -gt 0) {
        $projectId = $projData.result[0].projectId
        Write-Host "Using existing Firebase project from account: $projectId" -ForegroundColor Yellow
    } else {
        Write-Error "Could not create or select a Firebase project."
        exit 1
    }
}

Write-Host "Selected Project ID: $projectId" -ForegroundColor Green

# 3. Create or select Web App & fetch SDK config
$appsRaw = & npx.cmd -y firebase-tools apps:list WEB --project $projectId --json 2>$null | Out-String
$appsJson = $null
try { $appsJson = $appsRaw | ConvertFrom-Json } catch {}
$appId = $null
if ($appsJson -and $appsJson.result -and $appsJson.result.Count -gt 0) {
    $appId = $appsJson.result[0].appId
    Write-Host "Found existing Web App: $appId" -ForegroundColor Green
} else {
    Write-Host "Creating Web App 'SCORCHED Windows Client'..." -ForegroundColor Yellow
    $createAppRaw = & npx.cmd -y firebase-tools apps:create WEB "SCORCHED Windows Client" --project $projectId --json 2>$null | Out-String
    try {
        $createAppJson = $createAppRaw | ConvertFrom-Json
        $appId = $createAppJson.result.appId
    } catch {}
}

$sdkRaw = & npx.cmd -y firebase-tools apps:sdkconfig WEB --project $projectId --json 2>$null | Out-String
$sdkJson = $null
try { $sdkJson = $sdkRaw | ConvertFrom-Json } catch {}

$apiKey = ""
$databaseUrl = ""
if ($sdkJson -and $sdkJson.result -and $sdkJson.result.sdkConfig) {
    $cfg = $sdkJson.result.sdkConfig
    $apiKey = $cfg.apiKey
    if ($cfg.databaseURL) { $databaseUrl = $cfg.databaseURL }
    if ($cfg.appId) { $appId = $cfg.appId }
}

# 4. Ensure Realtime Database instance exists
if (-not $databaseUrl) {
    Write-Host "Checking/Creating Realtime Database instance for $projectId..." -ForegroundColor Yellow
    $defaultInst = "$projectId-default-rtdb"
    & npx.cmd -y firebase-tools database:instances:create $defaultInst --location us-central1 --project $projectId 2>&1 | Out-String | Write-Host
    $instRaw = & npx.cmd -y firebase-tools database:instances:list --project $projectId --json 2>$null | Out-String
    try {
        $instJson = $instRaw | ConvertFrom-Json
        if ($instJson.result -and $instJson.result.Count -gt 0) {
            $databaseUrl = $instJson.result[0].databaseUrl
        }
    } catch {}
    if (-not $databaseUrl) {
        $databaseUrl = "https://$projectId-default-rtdb.firebaseio.com"
    }
}

$databaseUrl = $databaseUrl.TrimEnd('/')
Write-Host "Live Credentials:" -ForegroundColor Cyan
Write-Host "  projectId   = $projectId"
Write-Host "  databaseURL = $databaseUrl"
Write-Host "  apiKey      = $apiKey"
Write-Host "  appId       = $appId"

# 5. Update .firebaserc and deploy database.rules.json
$firebaserc = @{
    projects = @{
        default = $projectId
    }
} | ConvertTo-Json -Depth 4
Set-Content -Path ".firebaserc" -Value $firebaserc -Encoding UTF8

Write-Host "Deploying database.rules.json to $projectId..." -ForegroundColor Yellow
& npx.cmd -y firebase-tools deploy --only database --project $projectId 2>&1 | Out-String | Write-Host

# 6. Seed /serverConfig/season1.json
try {
    $seedUrl = "$databaseUrl/serverConfig/season1.json"
    $seedBody = '{"seasonName":"Season 1: Super El Nino","maxTier":50,"bpXpPerTier":300,"premiumPassCostSc":1000,"updatedAt":' + [DateTimeOffset]::UtcNow.ToUnixTimeSeconds() + '}'
    Invoke-RestMethod -Uri $seedUrl -Method Put -Body $seedBody -ContentType "application/json" -TimeoutSec 10 | Out-Null
    Write-Host "Seeded /serverConfig/season1.json on live RTDB!" -ForegroundColor Green
} catch {
    Write-Host "Note: Seed REST PUT returned: $($_.Exception.Message)" -ForegroundColor Yellow
}

# 7. Write Assets/Resources/ScorchedFirebaseConfig.json
$resCfg = @{
    projectId = $projectId
    databaseUrl = $databaseUrl
    apiKey = $apiKey
    appId = $appId
    googleClientId = "563584335869-fgrhgmd47bqnekij5i8b5pr03ho849e6.apps.googleusercontent.com"
} | ConvertTo-Json -Depth 4
Set-Content -Path "Assets\Resources\ScorchedFirebaseConfig.json" -Value $resCfg -Encoding UTF8

# 8. Inject into Assets/Scripts/Backend/ScorchedFirebaseManager.cs
$csPath = "Assets\Scripts\Backend\ScorchedFirebaseManager.cs"
$csText = Get-Content -Path $csPath -Raw
$csText = [regex]::Replace($csText, 'public string FirebaseProjectId = "[^"]*";', "public string FirebaseProjectId = `"$projectId`";")
$csText = [regex]::Replace($csText, 'public string FirebaseDatabaseUrl = "[^"]*";', "public string FirebaseDatabaseUrl = `"$databaseUrl`";")
$csText = [regex]::Replace($csText, 'public string FirebaseWebApiKey = "[^"]*";', "public string FirebaseWebApiKey = `"$apiKey`";")
$csText = [regex]::Replace($csText, 'public string FirebaseAppId = "[^"]*";', "public string FirebaseAppId = `"$appId`";")
Set-Content -Path $csPath -Value $csText -Encoding UTF8

Write-Host "Successfully injected live Firebase credentials into ScorchedFirebaseManager.cs and ScorchedFirebaseConfig.json!" -ForegroundColor Green
