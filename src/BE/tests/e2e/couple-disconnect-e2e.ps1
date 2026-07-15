[CmdletBinding()]
param(
    [string]$ApiBaseUrl = 'http://localhost:5229'
)

$ErrorActionPreference = 'Stop'

function Get-RequiredEnvironmentVariable([string]$Name) {
    $value = [Environment]::GetEnvironmentVariable($Name)
    if ([string]::IsNullOrWhiteSpace($value)) {
        throw "Set environment variable $Name before running this end-to-end test."
    }

    return $value
}

function Invoke-Api([string]$Method, [string]$Path, [string]$Token, $Body = $null) {
    $headers = @{ Accept = 'application/json' }
    if ($Token) {
        $headers.Authorization = "Bearer $Token"
    }

    $request = @{
        Method = $Method
        Uri = "$ApiBaseUrl$Path"
        Headers = $headers
        ContentType = 'application/json'
    }
    if ($null -ne $Body) {
        $request.Body = $Body | ConvertTo-Json -Compress
    }

    try {
        $response = Invoke-WebRequest @request
        return [pscustomobject]@{
            StatusCode = [int]$response.StatusCode
            Body = $response.Content | ConvertFrom-Json
        }
    }
    catch {
        $response = $_.Exception.Response
        if ($null -eq $response) {
            throw
        }

        $reader = [System.IO.StreamReader]::new($response.GetResponseStream())
        $content = $reader.ReadToEnd()
        return [pscustomobject]@{
            StatusCode = [int]$response.StatusCode
            Body = if ($content) { $content | ConvertFrom-Json } else { $null }
        }
    }
}

function Assert-Equal($Expected, $Actual, [string]$Description) {
    if ($Expected -ne $Actual) {
        throw "$Description. Expected '$Expected', got '$Actual'."
    }
}

function Login([string]$Login, [string]$Password) {
    $result = Invoke-Api 'POST' '/api/auth/login' '' @{ login = $Login; password = $Password }
    Assert-Equal 200 $result.StatusCode "Login for $Login must succeed"
    if (-not $result.Body.success -or [string]::IsNullOrWhiteSpace($result.Body.data.accessToken)) {
        throw "Login for $Login did not return an access token."
    }

    return $result.Body.data.accessToken
}

$userOneLogin = Get-RequiredEnvironmentVariable 'DATINGWEB_E2E_USER_ONE_LOGIN'
$userOnePassword = Get-RequiredEnvironmentVariable 'DATINGWEB_E2E_USER_ONE_PASSWORD'
$userTwoLogin = Get-RequiredEnvironmentVariable 'DATINGWEB_E2E_USER_TWO_LOGIN'
$userTwoPassword = Get-RequiredEnvironmentVariable 'DATINGWEB_E2E_USER_TWO_PASSWORD'

$userOneToken = Login $userOneLogin $userOnePassword
$userTwoToken = Login $userTwoLogin $userTwoPassword

$userOneProfile = Invoke-Api 'GET' '/api/me' $userOneToken
$userTwoProfile = Invoke-Api 'GET' '/api/me' $userTwoToken
Assert-Equal 200 $userOneProfile.StatusCode 'User one profile lookup must succeed'
Assert-Equal 200 $userTwoProfile.StatusCode 'User two profile lookup must succeed'

$userOneCurrentBeforePairing = Invoke-Api 'GET' '/api/couples/current' $userOneToken
$userTwoCurrentBeforePairing = Invoke-Api 'GET' '/api/couples/current' $userTwoToken
Assert-Equal 404 $userOneCurrentBeforePairing.StatusCode 'User one must begin without an active couple'
Assert-Equal 404 $userTwoCurrentBeforePairing.StatusCode 'User two must begin without an active couple'

$invitation = Invoke-Api 'POST' '/api/couple-invitations' $userOneToken @{ receiverAuraId = $userTwoProfile.Body.data.auraId }
Assert-Equal 201 $invitation.StatusCode 'Creating the invitation must succeed'

$accepted = Invoke-Api 'POST' "/api/couple-invitations/$($invitation.Body.data.id)/accept" $userTwoToken @{}
Assert-Equal 200 $accepted.StatusCode 'Accepting the invitation must succeed'

$userOneCurrentAfterPairing = Invoke-Api 'GET' '/api/couples/current' $userOneToken
$userTwoCurrentAfterPairing = Invoke-Api 'GET' '/api/couples/current' $userTwoToken
Assert-Equal 200 $userOneCurrentAfterPairing.StatusCode 'User one must have an active couple after pairing'
Assert-Equal 200 $userTwoCurrentAfterPairing.StatusCode 'User two must have an active couple after pairing'
Assert-Equal $userOneCurrentAfterPairing.Body.data.id $userTwoCurrentAfterPairing.Body.data.id 'Both users must see the same couple'
Assert-Equal 'Active' $userOneCurrentAfterPairing.Body.data.status 'User one couple must be active after pairing'
Assert-Equal 'Active' $userTwoCurrentAfterPairing.Body.data.status 'User two couple must be active after pairing'

$cancellationRequest = Invoke-Api 'POST' '/api/couples/current/disconnection-requests' $userOneToken @{ reason = 'Both users agreed to end this connection.' }
Assert-Equal 201 $cancellationRequest.StatusCode 'Creating a cancellation request must succeed'
Assert-Equal 'PendingPartnerApproval' $cancellationRequest.Body.data.status 'Cancellation request must wait for partner approval'

$partnerVisibleRequest = Invoke-Api 'GET' '/api/couples/current/disconnection-request' $userTwoToken
Assert-Equal 200 $partnerVisibleRequest.StatusCode 'Partner must be able to view the cancellation request'
Assert-Equal $cancellationRequest.Body.data.id $partnerVisibleRequest.Body.data.id 'Partner must see the same cancellation request'

$response = Invoke-Api 'POST' "/api/couples/current/disconnection-requests/$($cancellationRequest.Body.data.id)/respond" $userTwoToken @{ approve = $true; reason = 'I also agree to end this connection.' }
Assert-Equal 200 $response.StatusCode 'Partner approval must succeed'
Assert-Equal 'PartnerApproved' $response.Body.data.status 'Approval response must report PartnerApproved'

$userOneCurrentAfterDisconnect = Invoke-Api 'GET' '/api/couples/current' $userOneToken
$userTwoCurrentAfterDisconnect = Invoke-Api 'GET' '/api/couples/current' $userTwoToken
Assert-Equal 404 $userOneCurrentAfterDisconnect.StatusCode 'User one must have no current couple after disconnect'
Assert-Equal 404 $userTwoCurrentAfterDisconnect.StatusCode 'User two must have no current couple after disconnect'
Assert-Equal 'COUPLE_NOT_FOUND' $userOneCurrentAfterDisconnect.Body.errors[0].code 'User one must receive the current-couple absence code'
Assert-Equal 'COUPLE_NOT_FOUND' $userTwoCurrentAfterDisconnect.Body.errors[0].code 'User two must receive the current-couple absence code'

Write-Host 'PASS: pairing -> cancellation request -> partner approval -> both current-couple checks returned COUPLE_NOT_FOUND.' -ForegroundColor Green
