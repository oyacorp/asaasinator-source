// SPDX-License-Identifier: AGPL-3.0-or-later
// Copyright (C) 2026 asaasinator contributors

namespace asaasinator.Services;

/// <summary>
/// One classified capability request: a source (connector, provider, account
/// or fetch host), an operation, and the scopes it needs. Classification comes
/// only from the maintainer-reviewed registry + trusted connector metadata —
/// never from app-, website- or model-supplied claims.
/// </summary>
public sealed record ProtectedCapability(
    string SourceKey,
    string SourceLabel,
    string Operation,
    string OperationLabel,
    IReadOnlyList<string> Scopes,
    bool IsProtected);

/// <summary>What the host approval prompt shows the user.</summary>
public sealed record ProtectionPrompt(
    string AppId,
    string SourceKey,
    string SourceLabel,
    string Operation,
    string OperationLabel,
    IReadOnlyList<string> Scopes);

/// <summary>A stored grant, as shown in Mine. Revocation is per grant row.</summary>
public sealed record ProtectedGrantInfo(
    string GrantId,
    string AppId,
    string SourceKey,
    string SourceLabel,
    string Operation,
    IReadOnlyList<string> Scopes,
    DateTimeOffset GrantedAt);

/// <summary>Host UI prompt abstraction. Production implementation talks to the shell modal.</summary>
public interface IProtectionPrompt
{
    Task<bool> AskAsync(ProtectionPrompt prompt);
}
