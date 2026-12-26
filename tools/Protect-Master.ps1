#Requires -Version 7.2
[CmdletBinding()]
param([Parameter(Mandatory)][ValidatePattern('^[A-Za-z0-9-]+/[A-Za-z0-9_.-]+$')][string]$Repository)
$ErrorActionPreference='Stop'
$endpoint="repos/$Repository/branches/master/protection"
$required='Wheel Tuning regression'
$info=gh api "repos/$Repository" | ConvertFrom-Json
if($LASTEXITCODE -or $info.default_branch -cne 'master' -or !$info.permissions.admin) {throw 'Administrator access and an existing master default branch are required.'}
$existing=gh api $endpoint 2>&1
if(!$LASTEXITCODE){
    $state=$existing|ConvertFrom-Json
    if (!$state.required_pull_request_reviews -or !$state.enforce_admins.enabled -or !$state.required_status_checks.strict) {
        throw 'Existing branch rules need review. Preserve those rules and enable required PRs, strict status checks and enforcement for admins.'
    }
    if($state.required_status_checks.contexts -cnotcontains $required) {
        @{contexts=@($required)} | ConvertTo-Json | gh api --method POST "$endpoint/required_status_checks/contexts" --input - --silent
        if($LASTEXITCODE){throw 'Cannot add the required CI check.'}
    }
} else {
    if(($existing -join ' ') -notmatch '404'){throw ($existing -join ' ')}
    $rules=@{
        required_status_checks=@{strict=$true;contexts=@($required)}
        enforce_admins=$true
        required_pull_request_reviews=@{required_approving_review_count=0;dismiss_stale_reviews=$true}
        restrictions=$null
        required_conversation_resolution=$true
        allow_force_pushes=$false
        allow_deletions=$false
    }
    $rules | ConvertTo-Json -Depth 5 | gh api --method PUT $endpoint --input - --silent
    if($LASTEXITCODE){throw 'GitHub could not enable master protection. Check administrator access and plan support for this repository.'}
}
$state=gh api $endpoint | ConvertFrom-Json
if($LASTEXITCODE -or !$state.required_pull_request_reviews -or !$state.enforce_admins.enabled -or
   !$state.required_status_checks.strict -or $state.required_status_checks.contexts -cnotcontains $required){
    throw 'GitHub did not confirm the required branch rules.'
}
Write-Output "Verified PRs and required regression checks on $Repository master."
