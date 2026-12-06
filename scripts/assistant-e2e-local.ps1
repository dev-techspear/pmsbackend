<#
.SYNOPSIS
  End-to-end assistant smoke against a running local API (real NVIDIA config).
  Chat “Create a task” requires a valid Assistant:Nvidia:ApiKey. Form submit/confirm do not.

.PARAMETER BaseUrl
  API root including /api/v1 (default http://localhost:8000/api/v1).
#>
[CmdletBinding()]
param(
    [string] $BaseUrl = 'http://localhost:8000/api/v1',
    [int] $UserId = 1,
    [string] $Email = 'asha.menon@techspear.dev',
    [string] $Username = 'asha.menon',
    [string] $Role = 'Admin',
    [int] $ProjectId = 1
)

$ErrorActionPreference = 'Stop'
$secret = '0ad7e425b1d48f0cefc36120b071b4b8f078e7d0689b2b0a001b430f2626799a'

function ConvertTo-Base64Url([byte[]] $bytes) {
    [Convert]::ToBase64String($bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_')
}

function New-LocalAccessToken {
    $header = ConvertTo-Base64Url ([Text.Encoding]::UTF8.GetBytes('{"alg":"HS256","typ":"JWT"}'))
    $now = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
    $exp = $now + 1800
    $nameId = 'http://schemas.xmlsoap.org/ws/2005/05/identity/claims/nameidentifier'
    $emailClaim = 'http://schemas.xmlsoap.org/ws/2005/05/identity/claims/emailaddress'
    $nameClaim = 'http://schemas.xmlsoap.org/ws/2005/05/identity/claims/name'
    $roleClaim = 'http://schemas.microsoft.com/ws/2008/06/identity/claims/role'
    $payloadObj = [ordered]@{
        $nameId = "$UserId"
        $emailClaim = $Email
        $nameClaim = $Username
        $roleClaim = $Role
        iat = $now
        exp = $exp
    }
    $payloadJson = ($payloadObj | ConvertTo-Json -Compress)
    $payload = ConvertTo-Base64Url ([Text.Encoding]::UTF8.GetBytes($payloadJson))
    $unsigned = "$header.$payload"
    $hmac = [System.Security.Cryptography.HMACSHA256]::new([Text.Encoding]::UTF8.GetBytes($secret))
    $sig = ConvertTo-Base64Url ($hmac.ComputeHash([Text.Encoding]::UTF8.GetBytes($unsigned)))
    return "$unsigned.$sig"
}

function Invoke-Assistant([string] $Method, [string] $Path, $Body, [string] $Token) {
    $headers = @{ Authorization = "Bearer $Token" }
    $uri = "$BaseUrl$Path"
    if ($null -eq $Body) {
        return Invoke-RestMethod -Method $Method -Uri $uri -Headers $headers
    }
    $json = $Body | ConvertTo-Json -Depth 8 -Compress
    return Invoke-RestMethod -Method $Method -Uri $uri -Headers $headers -ContentType 'application/json' -Body $json
}

Write-Host "Minting local JWT for $Email ..."
$token = New-LocalAccessToken

Write-Host "1) GET /assistant/session"
$session = Invoke-Assistant -Method GET -Path '/assistant/session' -Body $null -Token $token
if (-not $session.is_success -and -not $session.session_id -and -not $session.data) {
    # Envelope may already be unwrapped by some clients; tolerate both.
}
$sessionData = if ($session.data) { $session.data } else { $session }
Write-Host "   session_id=$($sessionData.session_id)"

Write-Host "2) POST /assistant/chat — Create a task"
$chat = Invoke-Assistant -Method POST -Path '/assistant/chat' -Token $token -Body @{ message = 'Create a task' }
$chatData = if ($chat.data) { $chat.data } else { $chat }
if ($chatData.response_type -ne 'form') { throw "Expected form, got $($chatData.response_type): $($chatData | ConvertTo-Json -Compress)" }
if ($chatData.data.form_type -ne 'create_task') { throw "Expected create_task form" }
Write-Host "   form ok ($($chatData.data.form_type))"

Write-Host "3) submit_form"
$taskName = "E2E Assistant Task $(Get-Date -Format 'HHmmss')"
$submit = Invoke-Assistant -Method POST -Path '/assistant/chat' -Token $token -Body @{
    message = ''
    action = 'submit_form'
    form_data = @{
        form_type = 'create_task'
        task_name = $taskName
        project_id = $ProjectId
    }
}
$submitData = if ($submit.data) { $submit.data } else { $submit }
if ($submitData.response_type -ne 'confirmation') { throw "Expected confirmation, got $($submitData.response_type)" }
$opId = $submitData.data.operation_id
if (-not $opId) { throw 'Missing operation_id' }
Write-Host "   operation_id=$opId"

Write-Host "4) confirm"
$confirm = Invoke-Assistant -Method POST -Path '/assistant/chat' -Token $token -Body @{
    message = ''
    action = 'confirm'
    operation_id = $opId
}
$confirmData = if ($confirm.data) { $confirm.data } else { $confirm }
if ($confirmData.response_type -ne 'chat') { throw "Expected chat after confirm, got $($confirmData.response_type)" }
$createdId = $confirmData.data.id
if (-not $createdId) { throw 'Confirm did not return created task id' }
Write-Host "   created task id=$createdId name=$($confirmData.data.task_name)"

Write-Host "5) cancel path — create form then cancel"
$submit2 = Invoke-Assistant -Method POST -Path '/assistant/chat' -Token $token -Body @{
    action = 'submit_form'
    form_data = @{
        form_type = 'create_task'
        task_name = "E2E Cancel Me $(Get-Date -Format 'HHmmss')"
        project_id = $ProjectId
    }
}
$submit2Data = if ($submit2.data) { $submit2.data } else { $submit2 }
$op2 = $submit2Data.data.operation_id
$cancel = Invoke-Assistant -Method POST -Path '/assistant/chat' -Token $token -Body @{
    action = 'cancel'
    operation_id = $op2
}
$cancelData = if ($cancel.data) { $cancel.data } else { $cancel }
Write-Host "   cancel response=$($cancelData.response)"

Write-Host "6) list tasks via chat"
$list = Invoke-Assistant -Method POST -Path '/assistant/chat' -Token $token -Body @{ message = 'Show my open tasks' }
$listData = if ($list.data) { $list.data } else { $list }
Write-Host "   response_type=$($listData.response_type)"

Write-Host ""
Write-Host "PASS — assistant E2E local smoke succeeded."
Write-Host "Created task id=$createdId ($taskName)"
