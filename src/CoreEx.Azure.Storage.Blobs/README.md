# CoreEx.Azure.Storage.Blobs

> Provides host-neutral, revision-pinned Azure Blob input and attempt-isolated streamed JSONL and CSV reports.

## Overview

`CoreEx.Azure.Storage.Blobs` provides helpers for reading an explicitly selected Blob revision and writing create-only, conditionally appended JSONL or CSV reports. It depends on `CoreEx.IO` and the Aspire Blob Storage client integration, and does not depend on Azure Functions.

The package leaves trigger handling, container provisioning, admission policy, diagnostics, business acceptance, deduplication and retention to the host/application. Its optional adapters connect Blob reports to the `CoreEx.IO` file-processing lifecycle without making file processing itself Azure-specific.

## Motivation

- Keep Azure storage concerns outside of host-neutral file-processing contracts and business models.
- Provide revision-aware input and explicit attempt reporting without claiming automatic retries or exactly-once behavior.

## Key capabilities

- 📌 **Revision-pinned input**: capture a Blob ETag and open fresh conditional streams so a changed source fails rather than silently switching content.
- 🧾 **Streamed attempt reports**: append create-only JSONL records or fixed-schema CSV rows without buffering report history.
- 🔗 **File-processing adapters**: connect report writers to `CoreEx.IO` lifecycle callbacks using explicit application-owned projections.
- 🛡️ **Conditional write safety**: use ETag and append-position conditions, explicit completion, and required CSV formula-handling policy.
- ☁️ **Host-owned client configuration**: accept caller-owned Azure SDK clients and support Aspire client registration without requiring an AppHost.

## Key types

| Type | Description |
|------|-------------|
| **[`BlobReadSource`](./BlobReadSource.cs)** | Captures a selected Blob revision and opens fresh ETag-conditioned read streams. |
| **[`BlobJsonlReport`](./BlobJsonlReport.cs)** | Streams compact JSONL attempt records to a create-only append Blob. |
| **[`BlobCsvReport`](./BlobCsvReport.cs)** | Streams fixed-column CSV rows with an explicit formula-handling policy. |
| **[`BlobJsonlFileReportAdapter`](./BlobJsonlFileReportAdapter.cs)** | Adapts the JSONL writer to `IFileProcessingReport`. |
| **[`BlobCsvFileReportAdapter`](./BlobCsvFileReportAdapter.cs)** | Adapts the CSV writer to `IFileProcessingReport` using a caller-supplied diagnostic projection. |
| **[`CsvFormulaHandling`](./CsvFormulaHandling.cs)** | Selects how formula-like values are rejected, prefixed or preserved in CSV output. |

## Related Namespaces

- **[`CoreEx.IO`](../CoreEx.IO/README.md)** - Defines the host-neutral file-processing lifecycle and report contracts used by the adapters.
- **[`CoreEx.Azure.Functions`](../CoreEx.Azure.Functions/README.md)** - Provides native Functions triggers that can supply Blob clients to host-owned processing.

## Additional Resources

- [Usage guide](./USAGE.md) - Client registration, revision-pinned input, JSONL/CSV report writers and file-processing adapters.
- [Aspire Azure Blob Storage integration](https://learn.microsoft.com/dotnet/aspire/storage/azure-storage-blobs-integration) - Registers and configures the host-owned Blob service client.

## AI Usage Guide

An [`AGENTS.md`](./AGENTS.md) file is included with this package. AI coding assistants can use it for client setup, report lifecycle constraints and safety boundaries.
