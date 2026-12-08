/*
 * NOTE: When adding, updating, or removing request configuration extensions in this file,
 * ensure the matching fluent methods on HttpRequestBuilder (CoreEx.Http.HttpRequestBuilder)
 * are also added, updated, or removed to keep both HTTP request configuration APIs in sync.
 */

namespace CoreEx;

public static partial class Extensions
{
    /// <summary>Sets the body to the JSON representation of the value, including JSON null. Rejects an existing body.</summary>
    /// <typeparam name="T">The value type.</typeparam>
    /// <param name="request">The HTTP request.</param>
    /// <param name="value">The value to serialize.</param>
    /// <param name="mediaType">The media type; defaults to application/json.</param>
    /// <param name="jsonSerializerOptions">The serializer options; defaults to <see cref="JsonDefaults.SerializerOptions"/>.</param>
    /// <returns>The request for fluent chaining.</returns>
    public static HttpRequestMessage WithJson<T>(this HttpRequestMessage request, T value, string? mediaType = null, JsonSerializerOptions? jsonSerializerOptions = null)
    {
        request.ThrowIfNull();
        if (request.Content is not null)
            throw new InvalidOperationException("The HTTP request body has already been assigned.");

        request.Content = JsonContent.Create(value, new MediaTypeHeaderValue(mediaType ?? MediaTypeNames.Application.Json), options: jsonSerializerOptions ?? JsonDefaults.SerializerOptions);
        return request;
    }

    /// <summary>Sets the body, rejecting an existing body. The request owns and disposes accepted content.</summary>
    /// <param name="request">The HTTP request.</param>
    /// <param name="content">The content; the caller retains ownership if assignment is rejected.</param>
    /// <returns>The request for fluent chaining.</returns>
    public static HttpRequestMessage WithContent(this HttpRequestMessage request, HttpContent content)
    {
        request.ThrowIfNull();
        if (request.Content is not null)
            throw new InvalidOperationException("The HTTP request body has already been assigned.");

        request.Content = content.ThrowIfNull();
        return request;
    }

    /// <summary>
    /// Adds the <see cref="HttpRequestMessage"/> <see cref="HttpRequestHeaders.IfMatch"/> with the specified <paramref name="etag"/> (where no <see langword="null"/>).
    /// </summary>
    /// <param name="request">The <see cref="HttpRequestMessage"/>.</param>
    /// <param name="etag">The entity tag value.</param>
    /// <returns>The <paramref name="request"/> to support fluent-style method-chaining.</returns>
    public static HttpRequestMessage WithIfMatch(this HttpRequestMessage request, string? etag)
    {
        request.ThrowIfNull();

        if (etag is not null)
            request.Headers.IfMatch.Add(new EntityTagHeaderValue(ETag.FormatETag(etag)));

        return request;
    }

    /// <summary>
    /// Adds the <see cref="HttpRequestMessage"/> <see cref="HttpRequestHeaders.IfNoneMatch"/> with the specified <paramref name="etag"/> (where no <see langword="null"/>).
    /// </summary>
    /// <param name="request">The <see cref="HttpRequestMessage"/>.</param>
    /// <param name="etag">The entity tag value.</param>
    /// <returns>The <paramref name="request"/> to support fluent-style method-chaining.</returns>
    public static HttpRequestMessage WithIfNoneMatch(this HttpRequestMessage request, string? etag)
    {
        request.ThrowIfNull();

        if (etag is not null)
            request.Headers.IfNoneMatch.Add(new EntityTagHeaderValue(ETag.FormatETag(etag)));

        return request;
    }

    /// <summary>
    /// Sets the <see cref="HttpRequestMessage"/> <see cref="HttpRequestMessage.Content"/> <see cref="HttpContent.Headers"/> <see cref="HttpContentHeaders.ContentType"/> to <see cref="HttpNames.MergePatchJsonMediaTypeName"/>.
    /// </summary>
    /// <param name="request">The <see cref="HttpRequestMessage"/>.</param>
    /// <returns>The <paramref name="request"/> to support fluent-style method-chaining.</returns>
    public static HttpRequestMessage WithMergePatchJsonContentType(this HttpRequestMessage request)
    {
        request.ThrowIfNull().Content?.Headers.ContentType = new MediaTypeHeaderValue(HttpNames.MergePatchJsonMediaTypeName);
        return request;
    }

    /// <summary>
    /// Adds the <see cref="HttpRequestMessage"/> <see cref="HttpNames.IdempotencyKeyHeaderName"/> with the specified <paramref name="idempotencyKey"/> or allow to default .
    /// </summary>
    /// <param name="request">The <see cref="HttpRequestMessage"/>.</param>
    /// <param name="idempotencyKey">The idempotency key.</param>
    /// <returns>The <paramref name="request"/> to support fluent-style method-chaining.</returns>
    /// <remarks>Where no <paramref name="idempotencyKey"/> is specified, a new <see cref="Guid"/> is generated and used.</remarks>
    public static HttpRequestMessage WithIdempotencyKey(this HttpRequestMessage request, string? idempotencyKey = null)
    {
        request.ThrowIfNull().Headers.Add(HttpNames.IdempotencyKeyHeaderName, Http.IdempotencyKeyHeader.Format(idempotencyKey ?? Guid.NewGuid().ToString()));
        return request;
    }

    /// <summary>
    /// Adds the <see cref="HttpNames.PreferHeaderName"/> <c>wait</c> preference (<see href="https://www.rfc-editor.org/rfc/rfc7240#section-4.3">RFC 7240</see>) requesting that the server wait up to the specified duration for a tracked operation to finish before responding.
    /// </summary>
    /// <param name="request">The <see cref="HttpRequestMessage"/>.</param>
    /// <param name="wait">The requested wait; sent as whole seconds, rounded up.</param>
    /// <returns>The <paramref name="request"/> to support fluent-style method-chaining.</returns>
    /// <remarks>Any existing <c>wait</c> preference is replaced; other preferences are retained. The preference is advisory: the server may cap or ignore it and respond with <c>202 Accepted</c> and an <see cref="HttpNames.OperationLocationHeaderName"/> to poll. The applied wait is indicated by the <see cref="HttpNames.PreferenceAppliedHeaderName"/> response header.</remarks>
    /// <exception cref="ArgumentOutOfRangeException">The <paramref name="wait"/> is not greater than zero.</exception>
    public static HttpRequestMessage WithPreferWait(this HttpRequestMessage request, TimeSpan wait)
    {
        request.ThrowIfNull();
        if (wait <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(wait), wait, "The wait must be greater than zero.");

        var seconds = (long)Math.Min(Math.Ceiling(wait.TotalSeconds), uint.MaxValue);
        var preferences = request.Headers.TryGetValues(HttpNames.PreferHeaderName, out var values) ? values.Where(v => !IsWaitPreference(v)).ToArray() : [];
        request.Headers.Remove(HttpNames.PreferHeaderName);
        foreach (var preference in preferences)
        {
            request.Headers.TryAddWithoutValidation(HttpNames.PreferHeaderName, preference);
        }

        request.Headers.TryAddWithoutValidation(HttpNames.PreferHeaderName, $"wait={seconds.ToString(CultureInfo.InvariantCulture)}");
        return request;
    }

    /// <summary>
    /// Determines whether a single <see cref="HttpNames.PreferHeaderName"/> value is a <c>wait</c> preference.
    /// </summary>
    private static bool IsWaitPreference(string preference)
    {
        var value = preference.AsSpan().Trim();
        var end = value.IndexOfAny("=; \t");
        return (end < 0 ? value : value[..end]).Equals("wait", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Adds <see cref="PagingArgs"/> to the <see cref="HttpRequestMessage"/> <see cref="HttpRequestMessage.RequestUri"/> by adding to the <see cref="Uri.Query"/>.
    /// </summary>
    /// <param name="request">The <see cref="HttpRequestMessage"/>.</param>
    /// <param name="paging">The <see cref="PagingArgs"/>.</param>
    /// <returns>The <paramref name="request"/> to support fluent-style method-chaining.</returns>
    public static HttpRequestMessage WithPaging(this HttpRequestMessage request, PagingArgs? paging)
        => request.ThrowIfNull().WithPaging(paging?.Skip, paging?.Take, paging?.IsCountRequested ?? false);

    /// <summary>
    /// Adds <see cref="PagingArgs"/> to the <see cref="HttpRequestMessage"/> <see cref="HttpRequestMessage.RequestUri"/> by adding to the <see cref="Uri.Query"/>.
    /// </summary>
    /// <param name="request">The <see cref="HttpRequestMessage"/>.</param>
    /// <param name="skip">The specified number of elements in a sequence to bypass.</param>
    /// <param name="take">The specified number of contiguous elements from the start of a sequence.</param>
    /// <param name="count">Indicates whether to get the total count when performing the underlying query</param>
    /// <returns>The <paramref name="request"/> to support fluent-style method-chaining.</returns>
    public static HttpRequestMessage WithPaging(this HttpRequestMessage request, long? skip = null, long? take = null, bool count = false)
        => AddQuery(request, qb => qb
            .AddQuery(HttpNames.PagingSkipQueryStringName, skip?.ToString())
            .AddQuery(HttpNames.PagingTakeQueryStringName, take?.ToString())
            .AddQuery(HttpNames.PagingCountQueryStringName, count ? "true" : null));

    /// <summary>
    /// Adds <see cref="QueryArgs"/> to the <see cref="HttpRequestMessage"/> <see cref="HttpRequestMessage.RequestUri"/> by adding to the <see cref="Uri.Query"/>.
    /// </summary>
    /// <param name="request">The <see cref="HttpRequestMessage"/>.</param>
    /// <param name="query">The <see cref="QueryArgs"/>.</param>
    /// <returns>The <paramref name="request"/> to support fluent-style method-chaining.</returns>
    public static HttpRequestMessage WithQuery(this HttpRequestMessage request, QueryArgs? query)
    {
        WithQuery(request, query?.Filter, query?.OrderBy, query?.IncludeFields, query?.ExcludeFields);
        if (query is null)
            return request;

        return AddQuery(request, qb => qb
            .AddQuery(HttpNames.QuerySearchQueryStringName, query.Search)
            .AddQuery(HttpNames.IncludeTextQueryStringName, query.IsIncludeText ? "true" : null)
            .AddQuery(HttpNames.IncludeInactiveQueryStringName, query.IsIncludeInactive ? "true" : null));
    }

    /// <summary>
    /// Adds the <see cref="QueryArgs.Search"/> free-text statement to the <see cref="HttpRequestMessage"/> <see cref="HttpRequestMessage.RequestUri"/> by adding to the <see cref="Uri.Query"/>.
    /// </summary>
    /// <param name="request">The <see cref="HttpRequestMessage"/>.</param>
    /// <param name="search">The free-text <c>$search</c> statement; ignored where <see langword="null"/> or white space.</param>
    /// <returns>The <paramref name="request"/> to support fluent-style method-chaining.</returns>
    public static HttpRequestMessage WithSearch(this HttpRequestMessage request, string? search)
        => AddQuery(request, qb => qb.AddQuery(HttpNames.QuerySearchQueryStringName, search));

    /// <summary>
    /// Adds <see cref="QueryArgs"/> to the <see cref="HttpRequestMessage"/> <see cref="HttpRequestMessage.RequestUri"/> by adding to the <see cref="Uri.Query"/>.
    /// </summary>
    /// <param name="request">The <see cref="HttpRequestMessage"/>.</param>
    /// <param name="filter">The basic dynamic <i>OData-like</i> <c>$filter</c> statement.</param>
    /// <param name="orderBy">The basic dynamic <i>OData-like</i> <c>$orderby</c> statement.</param>
    /// <param name="include">The list of <b>included</b> fields.</param>
    /// <param name="exclude">The list of <b>excluded</b> fields.</param>
    /// <returns>The <paramref name="request"/> to support fluent-style method-chaining.</returns>
    public static HttpRequestMessage WithQuery(this HttpRequestMessage request, string? filter = null, string? orderBy = null, IEnumerable<string>? include = null, IEnumerable<string>? exclude = null)
        => AddQuery(request, qb => qb
            .AddQuery(HttpNames.QueryFilterQueryStringName, filter)
            .AddQuery(HttpNames.QueryOrderByQueryStringName, orderBy)
            .AddQuery(HttpNames.IncludeFieldsQueryStringName, include is null ? null : string.Join(',', include.Select(i => i?.Trim()).Where(i => !string.IsNullOrEmpty(i))))
            .AddQuery(HttpNames.ExcludeFieldsQueryStringName, exclude is null ? null : string.Join(',', exclude.Select(e => e?.Trim()).Where(e => !string.IsNullOrEmpty(e)))));

    /// <summary>
    /// Adds <see cref="QueryArgs.IsIncludeText"/> <see langword="true"/> to the <see cref="HttpRequestMessage"/> <see cref="HttpRequestMessage.RequestUri"/> by adding to the <see cref="Uri.Query"/>.
    /// </summary>
    /// <param name="request">The <see cref="HttpRequestMessage"/>.</param>
    /// <returns>The <paramref name="request"/> to support fluent-style method-chaining.</returns>
    public static HttpRequestMessage WithIncludeText(this HttpRequestMessage request)
        => AddQuery(request, qb => qb.AddQuery(HttpNames.IncludeTextQueryStringName, "true"));

    /// <summary>
    /// Adds <see cref="QueryArgs.IsIncludeInactive"/> <see langword="true"/> to the <see cref="HttpRequestMessage"/> <see cref="HttpRequestMessage.RequestUri"/> by adding to the <see cref="Uri.Query"/>.
    /// </summary>
    /// <param name="request">The <see cref="HttpRequestMessage"/>.</param>
    /// <returns>The <paramref name="request"/> to support fluent-style method-chaining.</returns>
    public static HttpRequestMessage WithIncludeInactive(this HttpRequestMessage request)
        => AddQuery(request, qb => qb.AddQuery(HttpNames.IncludeInactiveQueryStringName, "true"));

    /// <summary>
    /// Adds <see cref="QueryArgs.IncludeFields"/> to the <see cref="HttpRequestMessage"/> <see cref="HttpRequestMessage.RequestUri"/> by adding to the <see cref="Uri.Query"/>.
    /// </summary>
    /// <param name="request">The <see cref="HttpRequestMessage"/>.</param>
    /// <param name="fields">The list of included fields.</param>
    /// <returns>The <paramref name="request"/> to support fluent-style method-chaining.</returns>
    public static HttpRequestMessage WithFields(this HttpRequestMessage request, params IEnumerable<string> fields) => WithQuery(request, include: fields);

    /// <summary>
    /// Adds <see cref="QueryArgs.ExcludeFields"/> to the <see cref="HttpRequestMessage"/> <see cref="HttpRequestMessage.RequestUri"/> by adding to the <see cref="Uri.Query"/>.
    /// </summary>
    /// <param name="request">The <see cref="HttpRequestMessage"/>.</param>
    /// <param name="fields">The list of excluded fields.</param>
    /// <returns>The <paramref name="request"/> to support fluent-style method-chaining.</returns>
    public static HttpRequestMessage WithoutFields(this HttpRequestMessage request, params IEnumerable<string> fields) => WithQuery(request, exclude: fields);

    /// <summary>
    /// Adds URI query parameters to the <see cref="Uri.Query"/>.
    /// </summary>
    private static HttpRequestMessage AddQuery(HttpRequestMessage request, Action<StringBuilder> queryBuilder)
    {
        request.ThrowIfNull();

        var builder = new UriBuilder(request.RequestUri!);
        var sb = new StringBuilder(builder.Query);

        queryBuilder(sb);

        builder.Query = sb.ToString();
        request.RequestUri = builder.Uri;

        return request;

    }

    /// <summary>
    /// Adds a URI query parameter to the <see cref="StringBuilder"/>.
    /// </summary>
    private static StringBuilder AddQuery(this StringBuilder sb, string name, string? value)
    {
        value = value?.Trim();
        if (string.IsNullOrEmpty(value))
            return sb;

        if (sb.Length > 0)
            sb.Append('&');

        sb.Append(name).Append('=').Append(Uri.EscapeDataString(value));
        return sb;
    }
}
