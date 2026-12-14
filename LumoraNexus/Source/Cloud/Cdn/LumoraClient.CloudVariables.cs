// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Lumora.Nexus.Cloud.Cdn;

// CloudVariableCache uses batch routes; single routes serve tools and definition owners. - xlinka
public sealed partial class LumoraClient
{
    public const int CloudVariableBatchMax = 32;

    private static string CloudVariablesRoot => $"{ServiceConfig.Current.ApiBase}/api/cloudvars";

    private static string Segment(string text) => Uri.EscapeDataString(text);

    private Task<ApiResponse<T>> CloudVariableCall<T>(HttpMethod method, string url, object? payload, CancellationToken ct)
        => SendAsync<T>(_api, method, url, payload == null ? null : CreateJsonContent(payload), auth: true, ct);

    public Task<ApiResponse<List<CloudVariableReadResult>>> ReadCloudVariables(IReadOnlyList<CloudVariableKey> items, CancellationToken ct = default)
        => CloudVariableCall<List<CloudVariableReadResult>>(HttpMethod.Post, $"{CloudVariablesRoot}/values/read", items, ct);

    public Task<ApiResponse<List<CloudVariableWriteResult>>> WriteCloudVariables(IReadOnlyList<CloudVariableWriteItem> items, CancellationToken ct = default)
        => CloudVariableCall<List<CloudVariableWriteResult>>(HttpMethod.Post, $"{CloudVariablesRoot}/values/write", items, ct);

    public Task<ApiResponse<CloudVariableReadResult>> GetCloudVariable(string ownerId, string path, CancellationToken ct = default)
        => CloudVariableCall<CloudVariableReadResult>(HttpMethod.Get, $"{CloudVariablesRoot}/values/{Segment(ownerId)}/{Segment(path)}", null, ct);

    public Task<ApiResponse<CloudVariableValueInfo>> SetCloudVariable(string ownerId, string path, string? value, CancellationToken ct = default)
        => CloudVariableCall<CloudVariableValueInfo>(HttpMethod.Put, $"{CloudVariablesRoot}/values/{Segment(ownerId)}/{Segment(path)}",
            new { Value = value }, ct);

    // resets to the definition's default
    public Task<ApiResponse<JsonElement>> ResetCloudVariable(string ownerId, string path, CancellationToken ct = default)
        => CloudVariableCall<JsonElement>(HttpMethod.Delete, $"{CloudVariablesRoot}/values/{Segment(ownerId)}/{Segment(path)}", null, ct);

    // values held by an account or one of the caller's groups, filtered to what the caller can read
    public Task<ApiResponse<List<CloudVariableValueInfo>>> ListHeldCloudVariables(string ownerId, int skip = 0, int take = 100, CancellationToken ct = default)
        => CloudVariableCall<List<CloudVariableValueInfo>>(HttpMethod.Get,
            $"{CloudVariablesRoot}/values/{Segment(ownerId)}?skip={skip}&take={take}", null, ct);

    public Task<ApiResponse<List<CloudVariableDefinitionInfo>>> ListCloudVariableDefinitions(string ownerId, CancellationToken ct = default)
        => CloudVariableCall<List<CloudVariableDefinitionInfo>>(HttpMethod.Get, $"{CloudVariablesRoot}/definitions/{Segment(ownerId)}", null, ct);

    public Task<ApiResponse<CloudVariableDefinitionInfo>> GetCloudVariableDefinition(string ownerId, string subpath, CancellationToken ct = default)
        => CloudVariableCall<CloudVariableDefinitionInfo>(HttpMethod.Get,
            $"{CloudVariablesRoot}/definitions/{Segment(ownerId)}/{Segment(subpath)}", null, ct);

    // create or update. a type change is refused while values exist
    public Task<ApiResponse<CloudVariableDefinitionInfo>> DefineCloudVariable(string ownerId, string subpath, CloudVariableDefinitionDraft draft,
        CancellationToken ct = default)
        => CloudVariableCall<CloudVariableDefinitionInfo>(HttpMethod.Put,
            $"{CloudVariablesRoot}/definitions/{Segment(ownerId)}/{Segment(subpath)}", draft, ct);

    // creates missing ones, never touches existing ones. max 32 per call
    public Task<ApiResponse<List<CloudVariableEnsureResult>>> EnsureCloudVariableDefinitions(string ownerId,
        IReadOnlyList<CloudVariableDefinitionDraft> drafts, CancellationToken ct = default)
        => CloudVariableCall<List<CloudVariableEnsureResult>>(HttpMethod.Post,
            $"{CloudVariablesRoot}/definitions/{Segment(ownerId)}/ensure", drafts, ct);

    // also deletes every value of it
    public Task<ApiResponse<JsonElement>> DeleteCloudVariableDefinition(string ownerId, string subpath, CancellationToken ct = default)
        => CloudVariableCall<JsonElement>(HttpMethod.Delete, $"{CloudVariablesRoot}/definitions/{Segment(ownerId)}/{Segment(subpath)}", null, ct);

    // every user's value for one definition, newest first, filtered by its list permissions
    public Task<ApiResponse<List<CloudVariableValueInfo>>> ListCloudVariableValues(string ownerId, string subpath, int skip = 0, int take = 100,
        CancellationToken ct = default)
        => CloudVariableCall<List<CloudVariableValueInfo>>(HttpMethod.Get,
            $"{CloudVariablesRoot}/definitions/{Segment(ownerId)}/{Segment(subpath)}/values?skip={skip}&take={take}", null, ct);
}
