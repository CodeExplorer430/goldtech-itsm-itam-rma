using System.Text.Json.Nodes;
using Microsoft.OpenApi;

namespace Goldtech.Api;

public static class OpenApiConfiguration
{
    public static IServiceCollection AddPilotOpenApi(this IServiceCollection services)
    {
        services.AddOpenApi(options => options.AddDocumentTransformer((document, _, _) =>
        {
            document.Info.Title = "Goldtech pilot API";
            document.Info.Version = "v1";
            document.Info.Description = "Academic pilot contract. HTTPS is required. Roles and lifecycle rules are pilot design decisions pending client validation. All dates use UTC; identifiers are UUIDs.";
            document.Servers = [new OpenApiServer { Url = "/" }];
            document.Components ??= new OpenApiComponents();
            document.Components.SecuritySchemes = new Dictionary<string, IOpenApiSecurityScheme>
            {
                ["bearer"] = new OpenApiSecurityScheme { Type = SecuritySchemeType.Http, Scheme = "bearer", BearerFormat = "opaque", Description = "Revocable eight-hour pilot session token from login; no refresh token." },
                ["cookie"] = new OpenApiSecurityScheme { Type = SecuritySchemeType.ApiKey, In = ParameterLocation.Cookie, Name = "__Host-Goldtech", Description = "Secure, HttpOnly, SameSite=Strict session cookie. Cookie-authenticated writes additionally require X-CSRF-TOKEN from /api/v1/auth/csrf." }
            };
            document.Components.Schemas ??= new Dictionary<string, IOpenApiSchema>();
            document.Components.Schemas["PilotProblem"] = ProblemSchema();
            ApplyTicketSchemas(document);
            ApplyAssetSchemas(document);
            ApplyReportSchemas(document);
            foreach (var (path, item) in document.Paths)
            {
                if (item.Operations is null) continue;
                foreach (var (method, operation) in item.Operations)
                {
                    var authenticated = path.StartsWith("/api/v1/", StringComparison.Ordinal) && path != "/api/v1/auth/login";
                    var write = method == HttpMethod.Post;
                    operation.OperationId ??= method.Method.ToLowerInvariant() + "_" + path.Trim('/').Replace('/', '_').Replace("{", "").Replace("}", "");
                    operation.Responses ??= new OpenApiResponses();
                    if (path == "/health/ready")
                    {
                        operation.Responses["503"] = new OpenApiResponse { Description = "Database readiness probe failed or timed out." };
                    }
                    if (path.EndsWith("/technical-report", StringComparison.Ordinal))
                    {
                        AddHeader(operation, "If-Match", false, "Optional quoted source asset version; changed source returns 412 when paging report sections.");
                        AddProblem(operation, document, "412", "Source asset changed; restart report paging from a fresh snapshot.");
                    }
                    if (authenticated)
                    {
                        operation.Security =
                        [
                            new OpenApiSecurityRequirement { [new OpenApiSecuritySchemeReference("bearer", document)] = [] },
                            new OpenApiSecurityRequirement { [new OpenApiSecuritySchemeReference("cookie", document)] = [] }
                        ];
                        AddProblem(operation, document, "401", "Authentication required or session expired/revoked.");
                        AddProblem(operation, document, "403", "Actor lacks permission for this operation.");
                        if (write) AddHeader(operation, "X-CSRF-TOKEN", false, "Required when using cookie authentication. Obtain from GET /api/v1/auth/csrf.");
                    }
                    if (path.StartsWith("/api/v1/directory", StringComparison.Ordinal))
                        AddProblem(operation, document, "400", "Invalid query or page limit.");
                    if (path.StartsWith("/api/v1/tickets", StringComparison.Ordinal) || path.StartsWith("/api/v1/product-service-cases", StringComparison.Ordinal) || path.StartsWith("/api/v1/assets", StringComparison.Ordinal))
                    {
                        AddProblem(operation, document, "400", "Invalid input, cursor or missing idempotency key.");
                        if (path.Contains("{id}", StringComparison.Ordinal) || path.StartsWith("/api/v1/assets/qr/", StringComparison.Ordinal)) AddProblem(operation, document, "404", "Record absent or outside actor's resource scope.");
                        if (write)
                        {
                            AddHeader(operation, "Idempotency-Key", true, "Nonblank key, maximum 128 characters. Scoped to actor and operation; identical requests replay for 24 hours, changed payload/precondition returns 409.");
                            AddProblem(operation, document, "409", "Invalid lifecycle transition, conflicting retry or conflicting data.");
                            if (path.Contains("{id}", StringComparison.Ordinal))
                            {
                                AddHeader(operation, "If-Match", true, "Quoted ticket version ETag from the last read. Missing returns 428; stale returns 412.");
                                AddProblem(operation, document, "412", "Ticket version changed; reload before retrying.");
                                AddProblem(operation, document, "428", "If-Match precondition required.");
                            }
                        }
                    }
                    if (path == "/api/v1/ai/document-drafts")
                        AddProblem(operation, document, "403", "Actor lacks permission, or ai_consent_required: the configured provider is external and externalProcessingConsent was not true.");
                    if (path.StartsWith("/api/v1/reports/", StringComparison.Ordinal))
                        AddProblem(operation, document, "429", "Operational report request limit exceeded.");
                    if (path == "/api/v1/auth/login")
                    {
                        AddHeader(operation, "Origin", false, "Required for useCookies=true; must exactly match the API origin.");
                        AddProblem(operation, document, "400", "Invalid login input.");
                        AddProblem(operation, document, "401", "Invalid credentials.");
                        AddProblem(operation, document, "403", "Same-origin cookie login required.");
                        AddProblem(operation, document, "429", "Login request limit exceeded.");
                    }
                    if (path.StartsWith("/api/v1/auth/", StringComparison.Ordinal)) AddAuthResponse(operation, path);
                    var emitsEtag = (path.StartsWith("/api/v1/tickets", StringComparison.Ordinal) || path.StartsWith("/api/v1/product-service-cases", StringComparison.Ordinal) || path.StartsWith("/api/v1/assets", StringComparison.Ordinal))
                        && (write
                            || path.EndsWith("/{id}", StringComparison.Ordinal)
                            || path == "/api/v1/tickets/{id}/diagnosis"
                            || path == "/api/v1/assets/qr/{token}"
                            || path == "/api/v1/assets/{id}/technical-report");
                    if (emitsEtag)
                    {
                        foreach (var (status, response) in operation.Responses)
                            if (status.StartsWith('2') && response is OpenApiResponse success)
                            {
                                success.Headers ??= new Dictionary<string, IOpenApiHeader>();
                                success.Headers["ETag"] = new OpenApiHeader { Description = "Quoted current record version; send unchanged in If-Match on the next write or paged report read.", Schema = new OpenApiSchema { Type = JsonSchemaType.String } };
                            }
                    }
                    foreach (var response in operation.Responses.Values.OfType<OpenApiResponse>())
                    {
                        response.Headers ??= new Dictionary<string, IOpenApiHeader>();
                        response.Headers["X-Correlation-ID"] = new OpenApiHeader { Description = "Server-generated request correlation identifier.", Schema = new OpenApiSchema { Type = JsonSchemaType.String } };
                    }
                }
            }
            return Task.CompletedTask;
        }));
        return services;
    }

    private static void ApplyTicketSchemas(OpenApiDocument document)
    {
        var schemas = document.Components!.Schemas!;
        schemas["ProductServiceStatus"] = StringEnum("Received", "Assigned", "Assessing", "Assessed", "Released");
        if (schemas.TryGetValue("ProductServiceCase", out var serviceCase) && serviceCase.Properties is { } caseProperties)
            caseProperties["status"] = new OpenApiSchemaReference("ProductServiceStatus", document);
        if (schemas.TryGetValue("ServiceCommand", out var serviceCommand) && serviceCommand.Properties is { } serviceCommandProperties && serviceCommandProperties.TryGetValue("reason", out var reason) && reason is OpenApiSchema reasonSchema)
            reasonSchema.MaxLength = 1000;
        schemas["TicketStatus"] = StringEnum("Open", "Assigned", "InProgress", "Resolved", "Closed");
        schemas["TicketSource"] = StringEnum("Web", "Phone", "Viber", "WalkIn", "VoIP");
        schemas["DiagnosisCauseStatus"] = StringEnum("ConfirmedCause", "CauseUnconfirmed", "NotApplicable", "LegacyUnknown");
        schemas["DiagnosisOutcomeStatus"] = StringEnum("VerifiedResolved", "WorkaroundApplied", "NotReproduced", "Unresolved", "LegacyUnknown");
        schemas["DiagnosisCauseInput"] = StringEnum("ConfirmedCause", "CauseUnconfirmed", "NotApplicable");
        schemas["DiagnosisOutcomeInput"] = StringEnum("VerifiedResolved", "WorkaroundApplied", "NotReproduced", "Unresolved");
        schemas["TicketPendingReason"] = StringEnum("WaitingForParts", "WaitingForEmployee", "WaitingForExternalApproval", "WaitingForVendor", "FurtherCheckingNeeded");
        if (schemas.TryGetValue("Ticket", out var ticket) && ticket.Properties is { } ticketProperties)
        {
            ticketProperties["status"] = new OpenApiSchemaReference("TicketStatus", document);
            ticketProperties["sourceChannel"] = new OpenApiSchemaReference("TicketSource", document);
            ticketProperties["pendingReason"] = NullableRef("TicketPendingReason", document);
        }
        if (schemas.TryGetValue("UnassignedTicketSummary", out var unassigned) && unassigned.Properties is { } unassignedProperties)
        {
            unassignedProperties["status"] = new OpenApiSchemaReference("TicketStatus", document);
            unassignedProperties["sourceChannel"] = new OpenApiSchemaReference("TicketSource", document);
        }
        if (schemas.TryGetValue("CreateTicket", out var create) && create.Properties is { } createProperties)
            createProperties["sourceChannel"] = new OpenApiSchemaReference("TicketSource", document) { Default = JsonValue.Create("Web") };
        if (schemas.TryGetValue("Diagnosis", out var diagnosis) && diagnosis.Properties is { } diagnosisProperties)
        {
            diagnosisProperties["causeStatus"] = new OpenApiSchemaReference("DiagnosisCauseStatus", document);
            diagnosisProperties["outcomeStatus"] = new OpenApiSchemaReference("DiagnosisOutcomeStatus", document);
        }
        if (schemas.TryGetValue("DiagnosisRequest", out var diagnosisRequest) && diagnosisRequest.Properties is { } diagnosisRequestProperties)
        {
            diagnosisRequestProperties["causeStatus"] = new OpenApiSchemaReference("DiagnosisCauseInput", document);
            diagnosisRequestProperties["outcomeStatus"] = new OpenApiSchemaReference("DiagnosisOutcomeInput", document);
            if (diagnosisRequest is OpenApiSchema requestSchema)
            {
                requestSchema.Required ??= new HashSet<string>();
                requestSchema.Required.Add("causeStatus");
                requestSchema.Required.Add("outcomeStatus");
            }
        }
        if (schemas.TryGetValue("PendingRequest", out var pending) && pending.Properties is { } pendingProperties)
            pendingProperties["pendingReason"] = NullableRef("TicketPendingReason", document);
        foreach (var name in new[] { "Ticket", "UnassignedTicketSummary", "CreateTicket", "TicketCommand", "DiagnosisRequest", "FindingsRequest", "Diagnosis", "ClaimRequest", "PendingRequest", "DirectoryUser" })
        {
            if (!schemas.TryGetValue(name, out var schema) || schema.Properties is not { } properties) continue;
            foreach (var (field, property) in properties)
            {
                if (property is not OpenApiSchema value) continue;
                if (field == "title") value.MaxLength = 200;
                else if (field is "equipmentReference" or "location" or "department" or "displayName") value.MaxLength = 120;
                else if (field == "pendingNote") value.MaxLength = 1000;
                else if (field is "description" or "text" or "diagnosis" or "evidence" or "findings" or "note") value.MaxLength = 10000;
                if ((name == "FindingsRequest" && field == "text") || (name == "CreateTicket" && field is "title" or "description") || (name == "DiagnosisRequest" && field is "diagnosis" or "evidence"))
                {
                    value.MinLength = 1;
                    value.Pattern = @"\S";
                }
            }
        }
        if (schemas.TryGetValue("LoginRequest", out var login) && login.Properties is { } loginProperties)
        {
            if (loginProperties.TryGetValue("username", out var username) && username is OpenApiSchema user)
            { user.MinLength = 1; user.MaxLength = 256; user.Pattern = @"\S"; }
            if (loginProperties.TryGetValue("password", out var password) && password is OpenApiSchema pass)
            { pass.MinLength = 1; pass.MaxLength = 1024; }
        }
    }

    private static void ApplyAssetSchemas(OpenApiDocument document)
    {
        var schemas = document.Components!.Schemas!;
        foreach (var name in new[] { "RegisterAsset", "AssetView", "InspectAsset", "ChangeComponent", "NewComponent" })
        {
            if (!schemas.TryGetValue(name, out var schema) || schema.Properties is not { } properties) continue;
            schema.Required?.Remove("qrToken");
            foreach (var field in new[] { "description", "condition", "location", "specifications", "observation", "conditionObserved", "notes", "category", "serialNumber", "slot" })
            {
                if (!properties.TryGetValue(field, out var candidate) || candidate is not OpenApiSchema value) continue;
                value.MaxLength = field switch { "specifications" => 10000, "observation" => 4000, "notes" => 2000, "condition" or "conditionObserved" or "category" or "slot" => 100, _ => 200 };
                if (field is not ("specifications" or "serialNumber")) { value.MinLength = 1; value.Pattern = @"\S"; }
            }
        }
        foreach (var name in new[] { "TransferCustody", "AssignAssetTechnician" })
            if (schemas.TryGetValue(name, out var schema) && schema.Properties is { } properties && properties.TryGetValue("note", out var note) && note is OpenApiSchema text)
                text.MaxLength = 2000;
    }

    private static void ApplyReportSchemas(OpenApiDocument document)
    {
        var schemas = document.Components!.Schemas!;
        schemas["TicketSummaryScope"] = StringEnum("company", "assigned", "personal");
        schemas["AssetSummaryScope"] = StringEnum("company", "restricted");
        schemas["RmaSummaryScope"] = StringEnum("company", "assigned", "restricted");
        if (schemas.TryGetValue("TicketSummarySection", out var tickets) && tickets.Properties is { } ticketProps)
            ticketProps["scope"] = new OpenApiSchemaReference("TicketSummaryScope", document);
        if (schemas.TryGetValue("AssetSummarySection", out var assets) && assets.Properties is { } assetProps)
            assetProps["scope"] = new OpenApiSchemaReference("AssetSummaryScope", document);
        if (schemas.TryGetValue("RmaSummarySection", out var rma) && rma.Properties is { } rmaProps)
            rmaProps["scope"] = new OpenApiSchemaReference("RmaSummaryScope", document);
    }

    private static OpenApiSchema StringEnum(params string[] values) => new()
    {
        Type = JsonSchemaType.String,
        Enum = values.Select(value => (JsonNode)JsonValue.Create(value)!).ToList()
    };

    private static OpenApiSchema NullableRef(string schemaId, OpenApiDocument document) => new()
    {
        OneOf =
        [
            new OpenApiSchema { Type = JsonSchemaType.Null },
            new OpenApiSchemaReference(schemaId, document)
        ]
    };

    private static void AddAuthResponse(OpenApiOperation operation, string path)
    {
        if (path.EndsWith("/logout", StringComparison.Ordinal))
        {
            operation.Responses!.Remove("200");
            operation.Responses["204"] = new OpenApiResponse { Description = "Current session revoked and browser cookie expired." };
            return;
        }
        var properties = new Dictionary<string, IOpenApiSchema>();
        var required = new HashSet<string>();
        if (path.EndsWith("/login", StringComparison.Ordinal))
        {
            properties["expiresAt"] = new OpenApiSchema { Type = JsonSchemaType.String, Format = "date-time" };
            properties["accessToken"] = new OpenApiSchema { Type = JsonSchemaType.String, Description = "Present only for native bearer login. Store securely and never log." };
            properties["tokenType"] = new OpenApiSchema { Type = JsonSchemaType.String, Description = "Bearer; present only for native login." };
            required.Add("expiresAt");
        }
        else if (path.EndsWith("/csrf", StringComparison.Ordinal))
        {
            properties["token"] = new OpenApiSchema { Type = JsonSchemaType.String };
            required.Add("token");
        }
        else if (path.EndsWith("/me", StringComparison.Ordinal))
        {
            properties["id"] = new OpenApiSchema { Type = JsonSchemaType.String, Format = "uuid" };
            properties["roles"] = new OpenApiSchema { Type = JsonSchemaType.Array, Items = new OpenApiSchema { Type = JsonSchemaType.String } };
            required.UnionWith(["id", "roles"]);
        }
        operation.Responses!["200"] = new OpenApiResponse
        {
            Description = path.EndsWith("/login", StringComparison.Ordinal) ? "Authenticated. Cookie mode sets a Secure HttpOnly cookie and returns expiry only; native mode returns bearer token and expiry." : "Success.",
            Content = new Dictionary<string, OpenApiMediaType> { ["application/json"] = new OpenApiMediaType { Schema = new OpenApiSchema { Type = JsonSchemaType.Object, Properties = properties, Required = required } } }
        };
    }

    private static void AddHeader(OpenApiOperation operation, string name, bool required, string description)
    {
        operation.Parameters ??= [];
        operation.Parameters.Add(new OpenApiParameter { Name = name, In = ParameterLocation.Header, Required = required, Description = description, Schema = new OpenApiSchema { Type = JsonSchemaType.String } });
    }

    private static void AddProblem(OpenApiOperation operation, OpenApiDocument document, string status, string description)
    {
        operation.Responses![status] = new OpenApiResponse
        {
            Description = description,
            Content = new Dictionary<string, OpenApiMediaType>
            {
                ["application/problem+json"] = new OpenApiMediaType { Schema = new OpenApiSchemaReference("PilotProblem", document) }
            }
        };
    }

    private static OpenApiSchema ProblemSchema() => new()
    {
        Type = JsonSchemaType.Object,
        Required = new HashSet<string> { "status", "title", "code", "correlationId" },
        Properties = new Dictionary<string, IOpenApiSchema>
        {
            ["type"] = new OpenApiSchema { Type = JsonSchemaType.String },
            ["title"] = new OpenApiSchema { Type = JsonSchemaType.String },
            ["status"] = new OpenApiSchema { Type = JsonSchemaType.Integer },
            ["detail"] = new OpenApiSchema { Type = JsonSchemaType.String },
            ["instance"] = new OpenApiSchema { Type = JsonSchemaType.String },
            ["code"] = new OpenApiSchema { Type = JsonSchemaType.String, Description = "Stable machine-readable error code; generic HTTP failures use http_<status>." },
            ["correlationId"] = new OpenApiSchema { Type = JsonSchemaType.String }
        }
    };
}
