using System.Reflection;
using System.Security;
using System.Text.Json;
using RegentAgent.Contracts.Operations;
using RegentAgent.Storage;

namespace RegentAgent.Operations;

public sealed class PlatformStatusService(
    JsonDocumentStore<PlatformComponentStatus> components,
    JsonDocumentStore<PlatformIncident> incidents,
    IHttpClientFactory httpClientFactory,
    IConfiguration configuration,
    IHostEnvironment environment,
    TimeProvider clock,
    JsonDocumentStore<OpsAuditRecord>? audits = null,
    OpsMutationJournal? journal = null,
    OpsCursorPager? pager = null,
    ServiceReadinessProbe? readinessProbe = null,
    OperationsStorageProbe? storageProbe = null,
    string? componentStatusPath = null,
    string? incidentStatusPath = null)
{
    private readonly OpsCursorPager cursorPager = pager ?? new OpsCursorPager(clock, new OpsCursorSigner(), new OpsSnapshotStore(clock));
    private readonly ServiceReadinessProbe statusProbe = readinessProbe ?? new ServiceReadinessProbe(httpClientFactory, clock);
    private readonly OperationsStorageProbe storageProbe = storageProbe
        ?? new OperationsStorageProbe(OperationsStorageProbe.ResolvePath(configuration, environment));
    private readonly string publicComponentsPath = Path.GetFullPath(componentStatusPath
        ?? Path.Combine(OperationsStorageProbe.ResolvePath(configuration, environment), "status-components.json"));
    private readonly string publicIncidentsPath = Path.GetFullPath(incidentStatusPath
        ?? Path.Combine(OperationsStorageProbe.ResolvePath(configuration, environment), "status-incidents.json"));
    private static readonly JsonSerializerOptions PublicJsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly IComparer<PublicIncidentProjection> PublicIncidentComparer =
        Comparer<PublicIncidentProjection>.Create((left, right) =>
        {
            var byStartedAt = right.StartedAt.CompareTo(left.StartedAt);
            return byStartedAt != 0 ? byStartedAt : left.Id.CompareTo(right.Id);
        });
    private static readonly string[] IncidentSorts = ["startedAt", "severity", "status", "id"];
    private static readonly string[] IncidentStatuses = ["Open", "Acknowledged", "Resolved"];
    private const string ComponentPersistenceFailureMessage =
        "One or more status components could not be persisted; showing in-memory results.";
    private const string IncidentReadFailureMessage =
        "Incident status could not be read; overall status may be incomplete.";
    internal const int MaximumPublicIncidents = 50;
    internal const int MaximumPublicIncidentTextLength = 20_000;
    internal const int MaximumPublicComponents = 16;
    internal const int MaximumPublicStatusFileBytes = 2 * 1024 * 1024;
    internal const int MaximumPublicIncidentRecords = 500;
    internal const int MaximumPublicStoredFieldLength = 16_384;
    internal const int MaximumPublicJsonTokens = 100_000;
    internal const int MaximumPublicResponseBytes = 64 * 1024;

    public async Task<PlatformStatusDto> GetAsync(CancellationToken cancellationToken)
    {
        await ReconcilePendingAsync(cancellationToken);
        var componentList = await components.GetAllAsync(cancellationToken);
        var incidentList = await incidents.GetAllAsync(cancellationToken);
        return BuildStatus(componentList, incidentList);
    }

    public async Task<PublicPlatformStatusDto> GetPublicAsync(CancellationToken cancellationToken)
    {
        try
        {
            var componentBytes = await ReadBoundedPublicFileAsync(publicComponentsPath, cancellationToken);
            var incidentBytes = await ReadBoundedPublicFileAsync(publicIncidentsPath, cancellationToken);
            ValidateBoundedPublicJson(componentBytes, MaximumPublicComponents);
            ValidateBoundedPublicJson(incidentBytes, MaximumPublicIncidentRecords);

            using var componentDocument = JsonDocument.Parse(componentBytes);
            using var incidentDocument = JsonDocument.Parse(incidentBytes);
            var componentList = ProjectPublicComponents(componentDocument.RootElement);
            var (recentIncidents, incidentSummary) = ProjectPublicIncidents(incidentDocument.RootElement);
            var status = new PublicPlatformStatusDto
            {
                OverallStatus = PublicOverallStatus(componentList, incidentSummary),
                SnapshotAt = OldestPublicCheck(componentList),
                LastRefreshedAt = NewestPublicCheck(componentList),
                GeneratedAt = clock.GetUtcNow(),
                Components = componentList,
                Incidents = BuildPublicIncidents(recentIncidents)
            };

            var serialized = JsonSerializer.SerializeToUtf8Bytes(status, PublicJsonOptions);
            return serialized.Length <= MaximumPublicResponseBytes ? status : DegradedPublicStatus();
        }
        catch (Exception exception) when (IsPublicStatusReadFailure(exception) && !cancellationToken.IsCancellationRequested)
        {
            return DegradedPublicStatus();
        }
    }

    public async Task<IncidentPage> ListIncidentsAsync(OpsListQuery query, string operatorId,
        CancellationToken cancellationToken)
    {
        operatorId = OpsValidation.OperatorId(operatorId);
        await ReconcilePendingAsync(cancellationToken);
        var normalized = OpsCursorPager.Normalize(query, "incidents", IncidentSorts, "startedAt", "desc",
            IncidentStatuses);
        var items = (await incidents.GetAllAsync(cancellationToken))
            .Where(item => normalized.Status is null || item.Status == normalized.Status)
            .Where(item => normalized.Search.Length == 0
                || item.Id.ToString().Contains(normalized.Search, StringComparison.OrdinalIgnoreCase)
                || item.Title.Contains(normalized.Search, StringComparison.OrdinalIgnoreCase)
                || item.Message.Contains(normalized.Search, StringComparison.OrdinalIgnoreCase)
                || item.Severity.Contains(normalized.Search, StringComparison.OrdinalIgnoreCase)
                || item.Commander.Contains(normalized.Search, StringComparison.OrdinalIgnoreCase)
                || item.Owner.Contains(normalized.Search, StringComparison.OrdinalIgnoreCase))
            .ToArray();
        var page = await cursorPager.PageAsync(items, normalized, operatorId, "incidents",
            item => item.Id.ToString(), item => IncidentCursorKey(item, normalized.Sort), cancellationToken);
        return new IncidentPage(page.Items, page.SnapshotAt, page.NextCursor, page.MatchedTotal, page.Truncated);
    }

    public Task<IncidentPage> ListIncidentsAsync(int? limit, CancellationToken cancellationToken) =>
        ListIncidentsAsync(new OpsListQuery(Limit: limit), "system", cancellationToken);

    public async Task<PlatformIncident> GetIncidentAsync(Guid id, CancellationToken cancellationToken)
    {
        await ReconcilePendingAsync(cancellationToken);
        return await incidents.GetAsync(id.ToString(), cancellationToken)
            ?? throw new KeyNotFoundException("Incident not found.");
    }

    public async Task<PlatformIncident> CreateIncidentAsync(CreatePlatformIncidentRequest request,
        string operatorId, string? requestId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var title = OpsValidation.RequiredText(request.Title, "Title", 200);
        var message = OpsValidation.RequiredText(request.Message, "Message", 4000);
        var publicImpact = PublicIncidentText.RequiredPublicImpact(request.PublicImpact);
        var severity = OpsValidation.RequiredText(request.Severity, "Severity", 4).ToUpperInvariant();
        if (severity is not ("SEV1" or "SEV2" or "SEV3" or "SEV4"))
            throw OpsValidation.InvalidArgument("Severity must be SEV1, SEV2, SEV3 or SEV4.");
        var commander = OpsValidation.RequiredText(request.Commander, "Commander", 200);
        var owner = OpsValidation.RequiredText(request.Owner, "Owner", 200);
        operatorId = OpsValidation.OperatorId(operatorId);
        await ReconcilePendingAsync(cancellationToken);
        var now = clock.GetUtcNow();
        var incident = new PlatformIncident
        {
            Title = title,
            Message = message,
            PublicImpact = publicImpact,
            Severity = severity,
            Commander = commander,
            Owner = owner,
            StartedAt = now,
            Status = "Open",
            Revision = 1,
            Timeline =
            [
                new IncidentTimelineEntry
                {
                    At = now,
                    Actor = operatorId,
                    Action = "created",
                    Message = message,
                    RequestId = requestId,
                    EvidenceRefs = []
                }
            ]
        };
        var audit = OpsAuditWriter.Create(clock, operatorId, "incident.created", incident.Id.ToString(),
            requestId, message, afterStatus: incident.Status, id: $"incident.created:{incident.Id:N}:1",
            details: new Dictionary<string, string?>
            {
                ["request_id"] = requestId,
                ["severity"] = severity,
                ["commander"] = commander,
                ["owner"] = owner
            });
        var state = OpsMutationJournal.State("incident.put", incident.Id.ToString(), incident.Revision, incident,
            true, auditIds: [audit.Id]);
        if (journal is not null)
            await journal.CommitAsync(OpsMutationJournal.MutationId($"incident:{incident.Id:N}:1", [state], [audit]),
                [state], [audit], cancellationToken);
        else
        {
            await incidents.PutAsync(incident.Id.ToString(), incident, cancellationToken);
            if (audits is not null) await OpsAuditWriter.WriteAsync(audits, audit, cancellationToken);
        }
        return incident;
    }

    public async Task<PlatformIncident> AcknowledgeIncidentAsync(Guid id, string operatorId,
        string? requestId, CancellationToken cancellationToken)
    {
        operatorId = OpsValidation.OperatorId(operatorId);
        await ReconcilePendingAsync(cancellationToken);
        using var lease = await OpsConcurrency.AcquireAsync($"incident:{id:N}", cancellationToken);
        var incident = await incidents.GetAsync(id.ToString(), cancellationToken)
            ?? throw new KeyNotFoundException("Incident not found.");
        if (incident.Status == "Resolved")
            throw OpsValidation.InvalidTransition("Resolved incidents cannot be acknowledged.");
        if (incident.Status == "Acknowledged") return incident;
        var beforeStatus = incident.Status;
        var now = clock.GetUtcNow();
        incident.Status = "Acknowledged";
        incident.AcknowledgedAt = now;
        incident.AcknowledgedBy = operatorId;
        incident.Revision++;
        incident.Timeline = [.. incident.Timeline, new IncidentTimelineEntry
        {
            At = now,
            Actor = operatorId,
            Action = "acknowledged",
            Message = "Incident acknowledged.",
            RequestId = requestId,
            EvidenceRefs = []
        }];
        var audit = OpsAuditWriter.Create(clock, operatorId, "incident.acknowledged", id.ToString(),
            requestId, "Incident acknowledged.", beforeStatus, "Acknowledged",
            $"incident.acknowledged:{id:N}:{incident.Revision}",
            details: new Dictionary<string, string?> { ["request_id"] = requestId });
        var state = OpsMutationJournal.State("incident.put", id.ToString(), incident.Revision, incident,
            auditIds: [audit.Id]);
        if (journal is not null)
            await journal.CommitAsync(OpsMutationJournal.MutationId($"incident:{id:N}:{incident.Revision}", [state], [audit]),
                [state], [audit], cancellationToken);
        else
        {
            await incidents.PutAsync(id.ToString(), incident, cancellationToken);
            if (audits is not null) await OpsAuditWriter.WriteAsync(audits, audit, cancellationToken);
        }
        return incident;
    }

    public async Task<PlatformIncident> ResolveIncidentAsync(Guid id, IncidentResolutionRequest request,
        string operatorId, string? requestId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var resolution = OpsValidation.RequiredText(request.Resolution, "Resolution", 4000);
        var evidenceRef = OpsValidation.RequiredText(request.EvidenceRef, "Evidence reference", 1000);
        var postmortemRef = OpsValidation.OptionalText(request.PostmortemRef, "Postmortem reference", 1000);
        operatorId = OpsValidation.OperatorId(operatorId);
        await ReconcilePendingAsync(cancellationToken);
        using var lease = await OpsConcurrency.AcquireAsync($"incident:{id:N}", cancellationToken);
        var incident = await incidents.GetAsync(id.ToString(), cancellationToken)
            ?? throw new KeyNotFoundException("Incident not found.");
        if (incident.Status == "Resolved")
            throw OpsValidation.InvalidTransition("Incident is already resolved.");
        if (incident.Status is not ("Open" or "Acknowledged"))
            throw OpsValidation.InvalidTransition("Incident cannot be resolved from its current state.");
        if ((incident.Severity is "SEV1" or "SEV2") && postmortemRef is null)
            throw OpsValidation.InvalidArgument("SEV1 and SEV2 incidents require a postmortem follow-up reference.");
        var beforeStatus = incident.Status;
        var now = clock.GetUtcNow();
        incident.Status = "Resolved";
        incident.ResolvedAt = now;
        incident.Resolution = resolution;
        incident.EvidenceRefs = [.. incident.EvidenceRefs, evidenceRef];
        incident.PostmortemRef = postmortemRef;
        incident.Revision++;
        incident.Timeline = [.. incident.Timeline, new IncidentTimelineEntry
        {
            At = now,
            Actor = operatorId,
            Action = "resolved",
            Message = resolution,
            RequestId = requestId,
            EvidenceRefs = [evidenceRef]
        }];
        var audit = OpsAuditWriter.Create(clock, operatorId, "incident.resolved", id.ToString(),
            requestId, resolution, beforeStatus, "Resolved", $"incident.resolved:{id:N}:{incident.Revision}",
            details: new Dictionary<string, string?>
            {
                ["request_id"] = requestId,
                ["evidence_ref"] = evidenceRef,
                ["evidence_refs"] = string.Join(',', incident.EvidenceRefs),
                ["postmortem_ref"] = postmortemRef,
                ["severity"] = incident.Severity
            });
        var state = OpsMutationJournal.State("incident.put", id.ToString(), incident.Revision, incident,
            auditIds: [audit.Id]);
        if (journal is not null)
            await journal.CommitAsync(OpsMutationJournal.MutationId($"incident:{id:N}:{incident.Revision}", [state], [audit]),
                [state], [audit], cancellationToken);
        else
        {
            await incidents.PutAsync(id.ToString(), incident, cancellationToken);
            if (audits is not null) await OpsAuditWriter.WriteAsync(audits, audit, cancellationToken);
        }
        return incident;
    }

    public async Task<PlatformStatusDto> RefreshAsync(CancellationToken cancellationToken)
    {
        await ReconcilePendingAsync(cancellationToken);
        var storageResult = await storageProbe.CheckAsync(cancellationToken);
        var refreshedComponents = new List<PlatformComponentStatus>
        {
            await statusProbe.CheckAsync("ControlPlane", configuration["Services:ControlPlane"], cancellationToken),
            await statusProbe.CheckAsync("Gateway", configuration["Services:Gateway"], cancellationToken),
            new()
            {
                Name = "Operations", Status = "Operational", LatencyMs = null,
                CheckedAt = clock.GetUtcNow(), Message = "Operations host is running."
            },
            new()
            {
                Name = "OperationsStorage", Status = storageResult.Operational ? "Operational" : "Down",
                LatencyMs = storageResult.LatencyMs, CheckedAt = clock.GetUtcNow(),
                Message = OperationsStorageMessage(storageResult.Operational, storageResult.Message)
            }
        };

        var componentPersistenceFailed = false;
        try
        {
            await components.DeleteAsync("LocalStorage", cancellationToken);
        }
        catch (Exception exception) when (IsStorageFailure(exception) && !cancellationToken.IsCancellationRequested)
        {
            componentPersistenceFailed = true;
        }

        foreach (var component in refreshedComponents)
        {
            try
            {
                await components.PutAsync(component.Name, component, cancellationToken);
            }
            catch (Exception exception) when (IsStorageFailure(exception) && !cancellationToken.IsCancellationRequested)
            {
                componentPersistenceFailed = true;
            }
        }

        var incidentRead = await ReadIncidentsBestEffortAsync(cancellationToken);
        return BuildStatus(refreshedComponents, incidentRead.Incidents,
            componentPersistenceFailed, incidentRead.Failed);
    }

    private PlatformStatusDto BuildStatus(IReadOnlyList<PlatformComponentStatus> componentList,
        IReadOnlyList<PlatformIncident> incidentList, bool componentPersistenceFailed = false,
        bool incidentReadFailed = false)
    {
        var generatedAt = clock.GetUtcNow();
        var componentsWithDiagnostics = componentList.ToList();
        if (componentPersistenceFailed)
            ApplyDiagnostic(componentsWithDiagnostics, "OperationsStorage", ComponentPersistenceFailureMessage);
        if (incidentReadFailed)
            ApplyDiagnostic(componentsWithDiagnostics, "Operations", IncidentReadFailureMessage);

        var orderedComponents = OrderComponents(componentsWithDiagnostics);
        var orderedIncidents = OrderIncidents(incidentList);
        var openIncidents = OpenIncidents(orderedIncidents);
        return new PlatformStatusDto
        {
            OverallStatus = OverallStatus(orderedComponents, openIncidents,
                componentPersistenceFailed || incidentReadFailed),
            SnapshotAt = OldestCheck(orderedComponents),
            LastRefreshedAt = NewestCheck(orderedComponents),
            GeneratedAt = generatedAt,
            DeploymentProfile = BuildDeploymentProfile(generatedAt),
            Components = orderedComponents,
            Incidents = orderedIncidents
        };
    }

    private static void ApplyDiagnostic(List<PlatformComponentStatus> components, string componentName,
        string message)
    {
        var index = components.FindIndex(component => component.Name == componentName);
        if (index < 0)
        {
            components.Add(new PlatformComponentStatus
            {
                Name = componentName,
                Status = "Degraded",
                LatencyMs = null,
                CheckedAt = null,
                Message = message
            });
            return;
        }

        var current = components[index];
        components[index] = new PlatformComponentStatus
        {
            Name = current.Name,
            Status = current.Status == "Down" ? "Down" : "Degraded",
            LatencyMs = current.LatencyMs,
            CheckedAt = current.CheckedAt == default ? null : current.CheckedAt,
            Message = string.IsNullOrWhiteSpace(current.Message) ? message : $"{current.Message} {message}"
        };
    }

    private async Task<(PlatformIncident[] Incidents, bool Failed)> ReadIncidentsBestEffortAsync(
        CancellationToken cancellationToken)
    {
        try
        {
            return ((await incidents.GetAllAsync(cancellationToken)).ToArray(), false);
        }
        catch (Exception exception) when (IsStorageFailure(exception) && !cancellationToken.IsCancellationRequested)
        {
            return ([], true);
        }
    }

    private static bool IsStorageFailure(Exception exception) =>
        exception is IOException or UnauthorizedAccessException or SecurityException or ArgumentException
            or NotSupportedException or JsonException;

    private static async Task<byte[]> ReadBoundedPublicFileAsync(string path, CancellationToken cancellationToken)
    {
        FileStream stream;
        try
        {
            stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
                bufferSize: 4096, useAsync: true);
        }
        catch (FileNotFoundException)
        {
            return "{}"u8.ToArray();
        }

        await using (stream)
        {
            if (stream.Length > MaximumPublicStatusFileBytes) throw new PublicStatusLimitException();

            var buffer = new byte[MaximumPublicStatusFileBytes + 1];
            var total = 0;
            while (total < buffer.Length)
            {
                var read = await stream.ReadAsync(buffer.AsMemory(total), cancellationToken);
                if (read == 0) break;
                total += read;
                if (total > MaximumPublicStatusFileBytes) throw new PublicStatusLimitException();
            }

            return buffer[..total];
        }
    }

    private static void ValidateBoundedPublicJson(byte[] bytes, int maximumRecords)
    {
        if (bytes.Length == 0) throw new JsonException("Public status storage is empty.");
        var reader = new Utf8JsonReader(bytes, new JsonReaderOptions { MaxDepth = 16 });
        var objects = new Stack<HashSet<string>>();
        var records = 0;
        var tokens = 0;
        var rootSeen = false;
        while (reader.Read())
        {
            if (++tokens > MaximumPublicJsonTokens) throw new PublicStatusLimitException();
            if (!rootSeen)
            {
                if (reader.TokenType != JsonTokenType.StartObject) throw new JsonException("Public status storage must be an object.");
                rootSeen = true;
            }

            if (reader.CurrentDepth == 1 && reader.TokenType == JsonTokenType.PropertyName
                && ++records > maximumRecords)
                throw new PublicStatusLimitException();
            if (reader.ValueSpan.Length > MaximumPublicStoredFieldLength)
                throw new PublicStatusLimitException();

            switch (reader.TokenType)
            {
                case JsonTokenType.StartObject:
                    objects.Push(new HashSet<string>(StringComparer.OrdinalIgnoreCase));
                    break;
                case JsonTokenType.PropertyName:
                    if (objects.Count == 0
                        || !objects.Peek().Add(reader.GetString() ?? throw new JsonException("Property name is missing.")))
                        throw new JsonException("Public status storage contains duplicate object properties.");
                    break;
                case JsonTokenType.EndObject:
                    if (objects.Count == 0) throw new JsonException("Public status storage contains an unmatched object end.");
                    objects.Pop();
                    break;
            }
        }
    }

    private static bool IsPublicStatusReadFailure(Exception exception) =>
        exception is PublicStatusLimitException or IOException or UnauthorizedAccessException or SecurityException
            or JsonException or ArgumentException or NotSupportedException or FormatException;

    private PublicPlatformStatusDto DegradedPublicStatus() => new()
    {
        OverallStatus = "Degraded",
        GeneratedAt = clock.GetUtcNow()
    };

    private static PublicPlatformComponentDto[] ProjectPublicComponents(JsonElement root)
    {
        var output = new List<PublicPlatformComponentDto>(MaximumPublicComponents);
        foreach (var property in root.EnumerateObject())
        {
            if (output.Count >= MaximumPublicComponents) throw new PublicStatusLimitException();
            output.Add(property.Value.ValueKind == JsonValueKind.Object
                ? ProjectPublicComponent(property.Value)
                : new PublicPlatformComponentDto());
        }

        return output.OrderBy(item => item.Name, StringComparer.Ordinal)
            .ThenBy(item => item.Status, StringComparer.Ordinal)
            .ThenBy(item => item.CheckedAt)
            .ToArray();
    }

    private static PublicPlatformComponentDto ProjectPublicComponent(JsonElement component)
    {
        var status = CanonicalPublicComponentStatus(ReadString(component, "Status"));
        return new PublicPlatformComponentDto
        {
            Name = CanonicalPublicComponentName(ReadString(component, "Name")),
            Status = status,
            LatencyMs = ReadNonNegativeInt32(component, "LatencyMs"),
            CheckedAt = ReadDateTimeOffset(component, "CheckedAt"),
            Message = status switch
            {
                "Operational" => "Component is operational.",
                "Degraded" => "Component is degraded.",
                "Down" => "Component is unavailable.",
                _ => "Component status is unknown."
            }
        };
    }

    private static string CanonicalPublicComponentName(string? value) => value switch
    {
        "ControlPlane" => "ControlPlane",
        "Gateway" => "Gateway",
        "Operations" => "Operations",
        "OperationsStorage" => "OperationsStorage",
        _ => "Unknown"
    };

    private static string CanonicalPublicComponentStatus(string? value) => value switch
    {
        "Operational" => "Operational",
        "Degraded" => "Degraded",
        "Down" => "Down",
        "Unknown" => "Unknown",
        _ => "Unknown"
    };

    private static string? ReadString(JsonElement record, params string[] propertyNames)
    {
        foreach (var property in record.EnumerateObject())
        {
            if (!propertyNames.Any(name => name.Equals(property.Name, StringComparison.OrdinalIgnoreCase))) continue;
            return property.Value.ValueKind == JsonValueKind.String ? property.Value.GetString() : null;
        }

        return null;
    }

    private static int? ReadNonNegativeInt32(JsonElement record, string propertyName)
    {
        foreach (var property in record.EnumerateObject())
        {
            if (!property.Name.Equals(propertyName, StringComparison.OrdinalIgnoreCase)) continue;
            return property.Value.ValueKind == JsonValueKind.Number
                && property.Value.TryGetInt32(out var value)
                && value >= 0
                ? value
                : null;
        }

        return null;
    }

    private static DateTimeOffset? ReadDateTimeOffset(JsonElement record, string propertyName)
    {
        foreach (var property in record.EnumerateObject())
        {
            if (!property.Name.Equals(propertyName, StringComparison.OrdinalIgnoreCase)) continue;
            if (property.Value.ValueKind != JsonValueKind.String
                || !property.Value.TryGetDateTimeOffset(out var value)
                || value == default) return null;
            return value;
        }

        return null;
    }

    private static (PublicIncidentProjection[] Recent, PublicIncidentSummary Summary) ProjectPublicIncidents(
        JsonElement root)
    {
        var recent = new List<PublicIncidentProjection>(MaximumPublicIncidents);
        var summary = new PublicIncidentSummary();
        foreach (var property in root.EnumerateObject())
        {
            if (property.Value.ValueKind != JsonValueKind.Object)
                throw new JsonException("Public incident storage contains an invalid record.");

            var persistedStatus = ReadString(property.Value, "Status");
            if (string.Equals(persistedStatus, "Resolved", StringComparison.OrdinalIgnoreCase)) continue;

            var severity = CanonicalPublicSeverity(ReadString(property.Value, "Severity"));
            summary.OpenCount++;
            summary.HasSev1 |= severity == "SEV1";
            var projection = new PublicIncidentProjection(
                ReadGuid(property.Value, "Id"),
                ReadString(property.Value, "Title") ?? string.Empty,
                severity,
                string.Equals(persistedStatus, "Acknowledged", StringComparison.OrdinalIgnoreCase)
                    ? "Acknowledged"
                    : "Open",
                ReadString(property.Value, "public_impact", "PublicImpact") ?? string.Empty,
                ReadDateTimeOffset(property.Value, "StartedAt") ?? default,
                ReadDateTimeOffset(property.Value, "ResolvedAt"));

            var index = recent.BinarySearch(projection, PublicIncidentComparer);
            if (index < 0) index = ~index;
            if (index >= MaximumPublicIncidents) continue;
            recent.Insert(index, projection);
            if (recent.Count > MaximumPublicIncidents) recent.RemoveAt(MaximumPublicIncidents);
        }

        return (recent.ToArray(), summary);
    }

    private static string CanonicalPublicSeverity(string? value) => value switch
    {
        "SEV1" => "SEV1",
        "SEV2" => "SEV2",
        "SEV3" => "SEV3",
        "SEV4" => "SEV4",
        _ => "SEV3"
    };

    private static Guid ReadGuid(JsonElement record, string propertyName)
    {
        foreach (var property in record.EnumerateObject())
        {
            if (!property.Name.Equals(propertyName, StringComparison.OrdinalIgnoreCase)) continue;
            return property.Value.ValueKind == JsonValueKind.String
                && Guid.TryParse(property.Value.GetString(), out var value)
                ? value
                : Guid.Empty;
        }

        return Guid.Empty;
    }

    private static PublicPlatformIncidentDto[] BuildPublicIncidents(
        IReadOnlyList<PublicIncidentProjection> openIncidents)
    {
        var output = new List<PublicPlatformIncidentDto>(MaximumPublicIncidents);
        var totalTextLength = 0;
        foreach (var incident in openIncidents.Take(MaximumPublicIncidents))
        {
            var title = PublicIncidentText.SanitizeTitle(incident.RawTitle);
            var message = PublicIncidentText.SanitizePublicImpact(incident.RawMessage);
            var textLength = title.Length + message.Length;
            if (textLength > MaximumPublicIncidentTextLength - totalTextLength) break;

            totalTextLength += textLength;
            output.Add(new PublicPlatformIncidentDto(
                incident.Id,
                title,
                incident.Severity,
                incident.Status,
                message,
                incident.StartedAt,
                incident.ResolvedAt));
        }

        return output.ToArray();
    }

    private static PlatformComponentStatus[] OrderComponents(IEnumerable<PlatformComponentStatus> components) =>
        components.OrderBy(item => item.Name).ToArray();

    private static PlatformIncident[] OrderIncidents(IEnumerable<PlatformIncident> incidents) =>
        incidents.OrderByDescending(item => item.StartedAt).ThenBy(item => item.Id).ToArray();

    private static OpsCursorKey IncidentCursorKey(PlatformIncident incident, string sort) => sort switch
    {
        "severity" => new(incident.Severity, null, null, incident.Id.ToString()),
        "status" => new(incident.Status, null, null, incident.Id.ToString()),
        "id" => new(incident.Id.ToString(), null, null, incident.Id.ToString()),
        _ => new(null, null, incident.StartedAt, incident.Id.ToString())
    };

    private static PlatformIncident[] OpenIncidents(IEnumerable<PlatformIncident> incidents) =>
        incidents.Where(item => !string.Equals(item.Status, "Resolved", StringComparison.OrdinalIgnoreCase)).ToArray();

    private Task ReconcilePendingAsync(CancellationToken cancellationToken) =>
        journal?.ReconcileAsync(cancellationToken) ?? Task.CompletedTask;

    private static DateTimeOffset? OldestCheck(IReadOnlyList<PlatformComponentStatus> components)
    {
        var checks = components.Where(IsActualCheck).Select(item => item.CheckedAt.GetValueOrDefault()).ToArray();
        return checks.Length == 0 ? null : checks.Min();
    }

    private static DateTimeOffset? NewestCheck(IReadOnlyList<PlatformComponentStatus> components)
    {
        var checks = components.Where(IsActualCheck).Select(item => item.CheckedAt.GetValueOrDefault()).ToArray();
        return checks.Length == 0 ? null : checks.Max();
    }

    private static bool IsActualCheck(PlatformComponentStatus component) =>
        component.CheckedAt is { } checkedAt && checkedAt != default;

    private static DateTimeOffset? OldestPublicCheck(IReadOnlyList<PublicPlatformComponentDto> components)
    {
        var checks = components.Where(item => item.CheckedAt is { } checkedAt && checkedAt != default)
            .Select(item => item.CheckedAt!.Value).ToArray();
        return checks.Length == 0 ? null : checks.Min();
    }

    private static DateTimeOffset? NewestPublicCheck(IReadOnlyList<PublicPlatformComponentDto> components)
    {
        var checks = components.Where(item => item.CheckedAt is { } checkedAt && checkedAt != default)
            .Select(item => item.CheckedAt!.Value).ToArray();
        return checks.Length == 0 ? null : checks.Max();
    }

    private static string PublicOverallStatus(IReadOnlyList<PublicPlatformComponentDto> components,
        PublicIncidentSummary incidents)
    {
        if (incidents.HasSev1) return "MajorOutage";
        var checkedComponents = components.Where(item => item.CheckedAt is { } checkedAt && checkedAt != default)
            .ToArray();
        if (checkedComponents.Length > 0 && checkedComponents.All(item => item.Status == "Down")) return "Down";
        if (checkedComponents.Any(item => item.Status == "Down")) return "Degraded";
        if (incidents.OpenCount > 0 || checkedComponents.Any(item => item.Status == "Degraded")) return "Degraded";
        if (components.Count > 0 && checkedComponents.Length == components.Count
            && components.All(item => item.Status == "Operational")) return "Operational";
        return "Unknown";
    }

    private static string OverallStatus(IReadOnlyList<PlatformComponentStatus> components,
        IReadOnlyList<PlatformIncident> openIncidents, bool statusDataIncomplete)
    {
        if (openIncidents.Any(item => item.Severity == "SEV1")) return "MajorOutage";
        if (statusDataIncomplete) return "Degraded";
        var checkedComponents = components.Where(IsActualCheck).ToArray();
        if (checkedComponents.Length > 0 && checkedComponents.All(item => item.Status == "Down")) return "Down";
        if (checkedComponents.Any(item => item.Status == "Down")) return "Degraded";
        if (openIncidents.Count > 0 || checkedComponents.Any(item => item.Status == "Degraded")) return "Degraded";
        if (components.Count > 0 && checkedComponents.Length == components.Count
            && components.All(item => item.Status == "Operational")) return "Operational";
        return "Unknown";
    }

    private DeploymentProfileDto BuildDeploymentProfile(DateTimeOffset readAt)
    {
        var configuredDeploymentId = configuration["Operations:DeploymentId"];
        return new DeploymentProfileDto
        {
            DeploymentId = string.IsNullOrWhiteSpace(configuredDeploymentId)
                ? null
                : configuredDeploymentId.Trim(),
            Environment = environment.EnvironmentName,
            BuildVersion = typeof(PlatformStatusService).Assembly
                .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion,
            ReadAt = readAt
        };
    }

    private static string OperationsStorageMessage(bool operational, string probeMessage) =>
        operational
            ? "Operations JSON filesystem write/read/delete probe passed."
            : probeMessage.Contains("timed out", StringComparison.OrdinalIgnoreCase)
                ? "Operations JSON filesystem capability probe timed out."
                : "Operations JSON filesystem capability probe failed.";

    private sealed record PublicIncidentProjection(
        Guid Id,
        string RawTitle,
        string Severity,
        string Status,
        string RawMessage,
        DateTimeOffset StartedAt,
        DateTimeOffset? ResolvedAt);

    private sealed class PublicIncidentSummary
    {
        public int OpenCount { get; set; }
        public bool HasSev1 { get; set; }
    }

    private sealed class PublicStatusLimitException : Exception;
}
