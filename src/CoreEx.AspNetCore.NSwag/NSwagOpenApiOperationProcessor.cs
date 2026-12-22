namespace CoreEx.AspNetCore.NSwag;

/// <summary>
/// Provides the <i>NSwag</i> <see cref="IOperationProcessor"/> implementation that leverages the <see cref="OpenApiOptions"/> and applies the relevant attributes to the generated output.
/// </summary>
/// <param name="options">The <see cref="OpenApiOptions"/>.</param>
internal sealed class NSwagOpenApiOperationProcessor(OpenApiOptions options) : IOperationProcessor
{
    /// <summary>
    /// Gets the <see cref="OpenApiOptions"/>.
    /// </summary>
    public OpenApiOptions Options { get; } = options.ThrowIfNull();

    /// <inheritdoc/>
    public bool Process(OperationProcessorContext context)
    {
        if (context is AspNetCoreOperationProcessorContext ctx)
        {
            HandleAcceptsAttribute(ctx);
            HandleQueryAttribute(ctx);
            HandlePagingAttribute(ctx);
            HandleIdempotencyKeyAttribute(ctx);
            HandlePublishTrackingAttribute(ctx);
            HandleOperationsMetadata(ctx);
            HandleProducesNotFoundProblemAttribute(ctx);
            HandleResponseProblemDetails(ctx);
            HandleNonNullableAttribute(ctx);

            if (Options.IncludeFieldsRequestHeaders)
                HandleRequestFieldQueryString(ctx);

            if (Options.IncludeMessagesResponseHeaders) 
                HandleMessagesResponseHeaders(ctx);
        }

        return true;
    }

    /// <summary>
    /// Handles the <see cref="AcceptsAttribute"/>.
    /// </summary>
    private static void HandleAcceptsAttribute(AspNetCoreOperationProcessorContext context)
    {
        var accepts = (AcceptsAttribute?)context.ApiDescription.ActionDescriptor.EndpointMetadata.FirstOrDefault(x => x is AcceptsAttribute);
        if (accepts is null)
            return;

        var body = new OpenApiRequestBody { IsRequired = !accepts.IsOptional };
        context.OperationDescription.Operation.RequestBody = body;

        var schema = GetOrGenerateSchemaForType(context, accepts.BodyType);
        foreach (var contentType in new[] { accepts.ContentType }.Concat(accepts.AdditionalContentTypes ?? []))
        {
            body.Content[contentType] = new OpenApiMediaType { Schema = schema };
        }
    }

    /// <summary>
    /// Handles the <see cref="QueryAttribute"/>.
    /// </summary>
    private void HandleQueryAttribute(AspNetCoreOperationProcessorContext context)
    {
        var query = (QueryAttribute?)context.ApiDescription.ActionDescriptor.EndpointMetadata.FirstOrDefault(x => x is QueryAttribute);
        if (query is null)
            return;

        if (query.SupportsFilter)
            context.OperationDescription.Operation.Parameters.Add(CreateParameter(HttpNames.QueryFilterQueryStringName, Options.QueryFilterText, JsonObjectType.String, $"{nameof(QueryArgs)}{nameof(QueryArgs.Filter)}"));

        if (query.SupportsOrderBy)
            context.OperationDescription.Operation.Parameters.Add(CreateParameter(HttpNames.QueryOrderByQueryStringName, Options.QueryOrderByText, JsonObjectType.String, $"{nameof(QueryArgs)}{nameof(QueryArgs.OrderBy)}"));

        if (query.SupportsSearch)
            context.OperationDescription.Operation.Parameters.Add(CreateParameter(HttpNames.QuerySearchQueryStringName, Options.QuerySearchText, JsonObjectType.String, $"{nameof(QueryArgs)}{nameof(QueryArgs.Search)}"));
    }

    /// <summary>
    /// Handles the <see cref="PagingAttribute"/>.
    /// </summary>
    private void HandlePagingAttribute(AspNetCoreOperationProcessorContext context)
    {
        var paging = (PagingAttribute?)context.ApiDescription.ActionDescriptor.EndpointMetadata.FirstOrDefault(x => x is PagingAttribute);
        if (paging is null)
            return;

        context.OperationDescription.Operation.Parameters.Add(CreateParameter(HttpNames.PagingSkipQueryStringName, Options.PagingSkipText, JsonObjectType.Integer, $"{nameof(PagingArgs)}{nameof(PagingArgs.Skip)}"));
        context.OperationDescription.Operation.Parameters.Add(CreateParameter(HttpNames.PagingTakeQueryStringName, Options.PagingTakeText, JsonObjectType.Integer, $"{nameof(PagingArgs)}{nameof(PagingArgs.Take)}"));
        if (paging.SupportsCount)
            context.OperationDescription.Operation.Parameters.Add(CreateParameter(HttpNames.PagingCountQueryStringName, Options.PagingCountText, JsonObjectType.Boolean, $"{nameof(PagingArgs)}{nameof(ITotalCount.IsCountRequested)}"));

        if (Options.IncludePagingResponseHeaders)
        {
            foreach (var r in context.OperationDescription.Operation.Responses.Where(r => int.TryParse(r.Key, out var code) && code >= 200 && code < 300))
            {
                r.Value.Headers[HttpNames.PagingSkipHeaderName] = new OpenApiHeader { Schema = new JsonSchema { Type = JsonObjectType.Integer }, OriginalName = $"{nameof(PagingResult)}{nameof(PagingResult.Skip)}", Description = Options.PagingSkipText };
                r.Value.Headers[HttpNames.PagingTakeHeaderName] = new OpenApiHeader { Schema = new JsonSchema { Type = JsonObjectType.Integer }, OriginalName = $"{nameof(PagingResult)}{nameof(PagingResult.Take)}", Description = Options.PagingTakeText };
                if (paging.SupportsCount)
                    r.Value.Headers[HttpNames.PagingTotalCountHeaderName] = new OpenApiHeader { Schema = new JsonSchema { Type = JsonObjectType.Integer, IsNullableRaw = true }, OriginalName = $"{nameof(PagingResult)}{nameof(PagingResult.TotalCount)}", Description = Options.PagingTotalCountText };
            }
        }
    }

    /// <summary>
    /// Handles the <see cref="IdempotencyKeyAttribute"/>.
    /// </summary>
    /// <param name="context"></param>
    private void HandleIdempotencyKeyAttribute(AspNetCoreOperationProcessorContext context)
    {
        var idempotencyKey = (IdempotencyKeyAttribute?)context.ApiDescription.ActionDescriptor.EndpointMetadata.FirstOrDefault(x => x is IdempotencyKeyAttribute);
        if (idempotencyKey is null)
            return;

        context.OperationDescription.Operation.Parameters.Add(new OpenApiParameter
        {
            Name = HttpNames.IdempotencyKeyHeaderName,
            OriginalName = nameof(IdempotencyKey),
            Description = Options.IdempotencyKeyText,
            Kind = OpenApiParameterKind.Header,
            Schema = new JsonSchema { Type = JsonObjectType.String, IsNullableRaw = !idempotencyKey.IsRequired }
        });
    }

    /// <summary>
    /// Handles the <see cref="PublishTrackingAttribute"/>.
    /// </summary>
    private void HandlePublishTrackingAttribute(AspNetCoreOperationProcessorContext context)
    {
        if (!context.ApiDescription.ActionDescriptor.EndpointMetadata.Any(x => x is PublishTrackingAttribute))
            return;

        var operation = context.OperationDescription.Operation;
        operation.Responses.Remove(((int)HttpStatusCode.OK).ToString());
        operation.Responses.Remove(((int)HttpStatusCode.Created).ToString());
        if (!operation.Parameters.Any(p => p.Kind == OpenApiParameterKind.Header && string.Equals(p.Name, "Prefer", StringComparison.OrdinalIgnoreCase)))
            operation.Parameters.Add(new OpenApiParameter { Name = "Prefer", Kind = OpenApiParameterKind.Header, Schema = new JsonSchema { Type = JsonObjectType.String }, Description = "Optional wait=N in seconds when the registered operation enables bounded waiting." });

        var acceptedCode = ((int)HttpStatusCode.Accepted).ToString();
        if (!operation.Responses.TryGetValue(acceptedCode, out var response))
        {
            response = new OpenApiResponse { Description = "The message was accepted for asynchronous processing." };
            operation.Responses.Add(acceptedCode, response);
        }

        response.Content.TryAdd(MediaTypeNames.Application.Json, new OpenApiMediaType { Schema = GetOrGenerateSchemaForType(context, typeof(OperationStatus)) });
        response.Headers.TryAdd("Location", new OpenApiHeader { Schema = new JsonSchema { Type = JsonObjectType.String, Format = "uri-reference" }, Description = "The operation status resource." });
        response.Headers.TryAdd("Operation-Location", new OpenApiHeader { Schema = new JsonSchema { Type = JsonObjectType.String, Format = "uri-reference" }, Description = "The operation status resource." });
        response.Headers.TryAdd("Retry-After", new OpenApiHeader { Schema = new JsonSchema { Type = JsonObjectType.Integer }, Description = "The suggested delay before polling the operation." });
        response.Links.TryAdd("getOperation", new OpenApiLink
        {
            OperationId = "CoreExOperationStatus",
            Parameters = { ["id"] = "$response.body#/id" }
        });

        var ok = new OpenApiResponse { Description = "The operation succeeded during an honored wait and returned inline JSON." };
        ok.Content.Add(MediaTypeNames.Application.Json, new OpenApiMediaType { Schema = new JsonSchema() });
        ok.Headers.Add("ETag", new OpenApiHeader { Schema = new JsonSchema { Type = JsonObjectType.String }, Description = "The inline result representation validator." });
        operation.Responses.Add("200", ok);
        operation.Responses.TryAdd("204", new OpenApiResponse { Description = "The operation succeeded during an honored wait without a result." });

        var redirect = new OpenApiResponse { Description = "The operation succeeded during an honored wait with an application-owned result location." };
        redirect.Headers.Add("Location", new OpenApiHeader { Schema = new JsonSchema { Type = JsonObjectType.String, Format = "uri-reference" }, Description = "The application-owned result resource." });
        operation.Responses.TryAdd("303", redirect);

        var problemSchema = GetOrGenerateSchemaForType(context, typeof(Microsoft.AspNetCore.Mvc.ProblemDetails));
        operation.Responses.TryAdd("409", new OpenApiResponse { Description = "The operation failed, was canceled, or expired during an honored wait.", Content = { [MediaTypeNames.Application.ProblemJson] = new OpenApiMediaType { Schema = problemSchema } } });
        operation.Responses.TryAdd("503", new OpenApiResponse { Description = "Operation tracking could not be observed after acceptance.", Content = { [MediaTypeNames.Application.ProblemJson] = new OpenApiMediaType { Schema = problemSchema } } });

        foreach (var code in new[] { "200", "202", "204", "303", "409", "503" })
        {
            var waitResponse = operation.Responses[code];
            waitResponse.Headers.TryAdd("Operation-Location", new OpenApiHeader { Schema = new JsonSchema { Type = JsonObjectType.String, Format = "uri-reference" }, Description = "The operation status resource, when an operation was accepted." });
            waitResponse.Headers.TryAdd("Preference-Applied", new OpenApiHeader { Schema = new JsonSchema { Type = JsonObjectType.String }, Description = "Indicates when the wait preference was honored; omitted for idempotent replays." });
            waitResponse.Headers.TryAdd("Vary", new OpenApiHeader { Schema = new JsonSchema { Type = JsonObjectType.String }, Description = "Includes Prefer when bounded waiting is enabled." });
        }

        operation.ExtensionData ??= new Dictionary<string, object?>();
        operation.ExtensionData.TryAdd("x-ms-long-running-operation", true);
        operation.ExtensionData.TryAdd("x-ms-long-running-operation-options", new Dictionary<string, object> { ["final-state-via"] = "operation-location" });

        if (Options.WarnWhenPublishMissingIdempotencyKey && context.ApiDescription.ActionDescriptor.EndpointMetadata.All(x => x is not IdempotencyKeyAttribute))
            System.Diagnostics.Trace.TraceWarning("Tracked publishing endpoint '{0}' has no IdempotencyKeyAttribute.", context.ApiDescription.ActionDescriptor.DisplayName);
    }

    /// <summary>
    /// Adds headers to the generic operations resource responses.
    /// </summary>
    private static void HandleOperationsMetadata(AspNetCoreOperationProcessorContext context)
    {
        var metadata = context.ApiDescription.ActionDescriptor.EndpointMetadata.OfType<OperationsEndpointMetadata>().FirstOrDefault();
        if (metadata is null)
            return;

        var responses = context.OperationDescription.Operation.Responses;
        switch (metadata.Kind)
        {
            case OperationsEndpointKind.Status:
                foreach (var response in responses)
                {
                    if (response.Key is "200" or "304")
                        response.Value.Headers.TryAdd("ETag", new OpenApiHeader { Schema = new JsonSchema { Type = JsonObjectType.String }, Description = "The operation-status representation validator." });

                    if (response.Key == ((int)HttpStatusCode.OK).ToString())
                    {
                        response.Value.Headers.TryAdd("Retry-After", new OpenApiHeader { Schema = new JsonSchema { Type = JsonObjectType.Integer }, Description = "The suggested delay before polling the operation." });
                        response.Value.Headers.TryAdd("Location", new OpenApiHeader { Schema = new JsonSchema { Type = JsonObjectType.String, Format = "uri-reference" }, Description = "The result resource, when one exists." });
                    }
                }
                break;
            case OperationsEndpointKind.Cancel:
                if (responses.TryGetValue(((int)HttpStatusCode.Accepted).ToString(), out var accepted))
                {
                    accepted.Headers.TryAdd("Location", new OpenApiHeader { Schema = new JsonSchema { Type = JsonObjectType.String, Format = "uri-reference" }, Description = "The operation status resource." });
                    accepted.Headers.TryAdd("Operation-Location", new OpenApiHeader { Schema = new JsonSchema { Type = JsonObjectType.String, Format = "uri-reference" }, Description = "The operation status resource." });
                    accepted.Headers.TryAdd("Retry-After", new OpenApiHeader { Schema = new JsonSchema { Type = JsonObjectType.Integer }, Description = "The suggested delay before polling the operation." });
                }
                break;
        }
    }

    /// <summary>
    /// Handles the <see cref="ProducesNotFoundProblemAttribute"/>.
    /// </summary>
    private static void HandleProducesNotFoundProblemAttribute(AspNetCoreOperationProcessorContext context)
    {
        var notFoundProblem = (ProducesNotFoundProblemAttribute?)context.ApiDescription.ActionDescriptor.EndpointMetadata.FirstOrDefault(x => x is ProducesNotFoundProblemAttribute);
        if (notFoundProblem is null)
            return;

        // Add the NotFound ProblemDetails response.
        var schema = GetOrGenerateSchemaForType(context, typeof(Microsoft.AspNetCore.Mvc.ProblemDetails));
        var key = ((int)HttpStatusCode.NotFound).ToString();
        if (!context.OperationDescription.Operation.Responses.ContainsKey(key))
            context.OperationDescription.Operation.Responses[key] = new OpenApiResponse { Content = { [MediaTypeNames.Application.ProblemJson] = new OpenApiMediaType { Schema = schema } } };
    }

    /// <summary>
    /// Handles the response problems.
    /// </summary>
    private void HandleResponseProblemDetails(AspNetCoreOperationProcessorContext context)
    {
        if (options.IncludeValidationProblemDetailsHttpStatusCodes)
        {
            var schema = GetOrGenerateSchemaForType(context, typeof(Microsoft.AspNetCore.Mvc.ValidationProblemDetails));

            foreach (var sc in options.ValidationProblemDetailsHttpStatusCodes)
            {
                var key = ((int)sc).ToString();
                if (!context.OperationDescription.Operation.Responses.ContainsKey(key))
                    context.OperationDescription.Operation.Responses[key] = new OpenApiResponse { Content = { [MediaTypeNames.Application.ProblemJson] = new OpenApiMediaType { Schema = schema } } };
            }
        }

        if (options.IncludeProblemDetailsHttpStatusCodes)
        {
            var schema = GetOrGenerateSchemaForType(context, typeof(Microsoft.AspNetCore.Mvc.ProblemDetails));

            foreach (var sc in options.ProblemDetailsHttpStatusCodes)
            {
                var key = ((int)sc).ToString();
                if (!context.OperationDescription.Operation.Responses.ContainsKey(key))
                    context.OperationDescription.Operation.Responses[key] = new OpenApiResponse { Content = { [MediaTypeNames.Application.ProblemJson] = new OpenApiMediaType { Schema = schema } } };
            }
        }
    }

    /// <summary>
    /// Handles the <see cref="NonNullableAttribute"/> by marking the corresponding schema properties as non-nullable, regardless of the nullability declared in code.
    /// </summary>
    /// <remarks>Walks the types reachable from the operation request and response bodies; the walk is idempotent so it is safe for types shared across operations.</remarks>
    private void HandleNonNullableAttribute(AspNetCoreOperationProcessorContext context)
    {
        var visited = new HashSet<Type>();
        var api = context.ApiDescription;

        foreach (var p in api.ParameterDescriptions)
            ApplyNotNull(context, p.Type, visited);

        foreach (var r in api.SupportedResponseTypes)
            ApplyNotNull(context, r.Type, visited);

        if (api.ActionDescriptor.EndpointMetadata.FirstOrDefault(x => x is AcceptsAttribute) is AcceptsAttribute accepts)
            ApplyNotNull(context, accepts.BodyType, visited);
    }

    /// <summary>
    /// Applies the <see cref="NonNullableAttribute"/> to the schema for the <paramref name="type"/> and recursively to its generic arguments and property types.
    /// </summary>
    private void ApplyNotNull(AspNetCoreOperationProcessorContext context, Type? type, HashSet<Type> visited)
    {
        if (type is null || type == typeof(void))
            return;

        if (type.IsArray)
        {
            ApplyNotNull(context, type.GetElementType(), visited);
            return;
        }

        if (Nullable.GetUnderlyingType(type) is Type underlying)
        {
            ApplyNotNull(context, underlying, visited);
            return;
        }

        if (!visited.Add(type))
            return;

        if (type.IsGenericType)
        {
            foreach (var arg in type.GetGenericArguments())
                ApplyNotNull(context, arg, visited);
        }

        // Framework types have nothing to mark up beyond their generic arguments.
        if (type.IsEnum || type.IsPrimitive || type.Namespace is null || IsFrameworkNamespace(type.Namespace, "System") || IsFrameworkNamespace(type.Namespace, "Microsoft"))
            return;

        var schema = context.SchemaGenerator.Generate(type, context.SchemaResolver).ActualSchema;
        var jso = (context.SchemaGenerator.Settings as SystemTextJsonSchemaGeneratorSettings)?.SerializerOptions ?? Options.JsonSerializerOptions;

        foreach (var pi in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (pi.IsDefined(typeof(JsonIgnoreAttribute), true))
                continue;

            var name = pi.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name ?? jso?.PropertyNamingPolicy?.ConvertName(pi.Name) ?? pi.Name;
            if (!schema.ActualProperties.TryGetValue(name, out var property))
                continue;

            if (pi.PropertyType.IsGenericType && pi.PropertyType.GetGenericTypeDefinition() == typeof(Optional<>))
                ApplyOptionalProperty(context, schema, property, pi, name);

            if (pi.IsDefined(typeof(NonNullableAttribute), true))
            {
                property.IsNullableRaw = false;
                property.Type &= ~JsonObjectType.Null;
            }

            ApplyNotNull(context, pi.PropertyType.IsGenericType && pi.PropertyType.GetGenericTypeDefinition() == typeof(Optional<>)
                ? pi.PropertyType.GetGenericArguments()[0]
                : pi.PropertyType, visited);
        }
    }

    /// <summary>
    /// Replaces an Optional wrapper schema with its inner schema and makes the containing property non-required.
    /// </summary>
    private static void ApplyOptionalProperty(AspNetCoreOperationProcessorContext context, JsonSchema schema, JsonSchemaProperty property, PropertyInfo propertyInfo, string jsonName)
    {
        var optionalType = propertyInfo.PropertyType.GetGenericArguments()[0];
        var nullableInfo = new NullabilityInfoContext().Create(propertyInfo);
        var innerIsNullable = Nullable.GetUnderlyingType(optionalType) is not null
            || nullableInfo.GenericTypeArguments.FirstOrDefault()?.ReadState == NullabilityState.Nullable;

        var innerType = Nullable.GetUnderlyingType(optionalType) ?? optionalType;
        var generatedInnerSchema = context.SchemaGenerator.Generate(innerType, context.SchemaResolver);
        var innerSchema = generatedInnerSchema.ActualSchema;
        var innerJsonType = generatedInnerSchema.Reference is not null ? JsonObjectType.None
            : innerType == typeof(string) ? JsonObjectType.String
            : innerType == typeof(bool) ? JsonObjectType.Boolean
            : innerType == typeof(byte) || innerType == typeof(short) || innerType == typeof(int) || innerType == typeof(long) ? JsonObjectType.Integer
            : innerType == typeof(float) || innerType == typeof(double) || innerType == typeof(decimal) ? JsonObjectType.Number
            : innerSchema.Type;

        schema.RequiredProperties.Remove(jsonName);
        property.IsRequired = false;
        property.Reference = generatedInnerSchema.Reference;
        property.Type = innerJsonType;
        property.Format = innerSchema.Format;
        property.IsNullableRaw = innerIsNullable;
        property.Type = innerIsNullable ? property.Type | JsonObjectType.Null : property.Type & ~JsonObjectType.Null;

        if (generatedInnerSchema.Reference is null)
        {
            property.Item = innerSchema.Item;
            property.AdditionalPropertiesSchema = innerSchema.AdditionalPropertiesSchema;
            property.Properties.Clear();
            foreach (var innerProperty in innerSchema.Properties)
                property.Properties.Add(innerProperty.Key, innerProperty.Value);

            property.RequiredProperties.Clear();
            foreach (var requiredProperty in innerSchema.RequiredProperties)
                property.RequiredProperties.Add(requiredProperty);
        }

        if (innerSchema.Enumeration.Count > 0)
        {
            property.Enumeration.Clear();
            foreach (var value in innerSchema.Enumeration)
                property.Enumeration.Add(value);
        }
    }

    /// <summary>
    /// Gets or generates the schema for the specified <paramref name="type"/>.
    /// </summary>
    private static JsonSchema GetOrGenerateSchemaForType(AspNetCoreOperationProcessorContext context, Type type)
    {
        var schema = context.SchemaGenerator.Generate(type, context.SchemaResolver);

        if (schema.Reference is not null)
            return new JsonSchema { Reference = schema.Reference };

        var name = schema.Title ?? type.Name;
        context.Document.Components.Schemas[name] = schema.ActualSchema;
        return new JsonSchema { Reference = schema.ActualSchema };
    }

    /// <summary>
    /// Handles the <see cref="HttpNames.WarningMessagesHeaderName"/> and <see cref="HttpNames.InfoMessagesHeaderName"/> response headers.
    /// </summary>
    private void HandleMessagesResponseHeaders(AspNetCoreOperationProcessorContext context)
    {
        foreach (var r in context.OperationDescription.Operation.Responses.Where(x => int.TryParse(x.Key, out var sc) && sc < 400))
        {
            r.Value.Headers[HttpNames.WarningMessagesHeaderName] = new OpenApiHeader { Schema = new JsonSchema { Type = JsonObjectType.Array, Item = new JsonSchema { Type = JsonObjectType.String } }, OriginalName = "WarningMessages", Description = Options.WarningMessagesText };
            r.Value.Headers[HttpNames.InfoMessagesHeaderName] = new OpenApiHeader { Schema = new JsonSchema { Type = JsonObjectType.Array, Item = new JsonSchema { Type = JsonObjectType.String } }, OriginalName = "InfoMessages", Description = Options.InfoMessagesText };
        }
    }

    /// <summary>
    /// Handles the <see cref="HttpNames.IncludeFieldsQueryStringName"/> and <see cref="HttpNames.ExcludeFieldsQueryStringName"/>.
    /// </summary>
    private void HandleRequestFieldQueryString(AspNetCoreOperationProcessorContext context)
    {
        if (context.OperationDescription.Method.Equals(HttpMethods.Get, StringComparison.OrdinalIgnoreCase) && context.OperationDescription.Operation.Responses.Any(x => int.TryParse(x.Key, out var sc) && sc < 400 && x.Value.Content.ContainsKey(MediaTypeNames.Application.Json)))
        {
            context.OperationDescription.Operation.Parameters.Add(CreateParameter(HttpNames.IncludeFieldsQueryStringName, Options.IncludeFieldsText, JsonObjectType.String, $"{nameof(PagingArgs)}{nameof(QueryArgs.IncludeFields)}"));
            context.OperationDescription.Operation.Parameters.Add(CreateParameter(HttpNames.ExcludeFieldsQueryStringName, Options.ExcludeFieldsText, JsonObjectType.String, $"{nameof(PagingArgs)}{nameof(QueryArgs.ExcludeFields)}"));
        }
    }

    /// <summary>
    /// Create the parameter definition.
    /// </summary>
    private static OpenApiParameter CreateParameter(string name, string description, JsonObjectType type, string? original = null) => new()
    {
        Name = name,
        OriginalName = original ?? name,
        Description = description,
        Kind = OpenApiParameterKind.Query,
        Schema = new JsonSchema { Type = type }
    };

    /// <summary>
    /// Determines whether the <paramref name="ns"/> is the <paramref name="root"/> framework namespace or one of its dotted sub-namespaces (e.g. <c>System.Collections</c>, but not <c>Systematic</c>).
    /// </summary>
    private static bool IsFrameworkNamespace(string ns, string root) => ns.StartsWith(root, StringComparison.Ordinal) && (ns.Length == root.Length || ns[root.Length] == '.');
}
