import { chmodSync, mkdtempSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { createBuilder } from "./.aspire/modules/aspire.mjs";

const builder = await createBuilder();

// OpenSearch runs as user 1000 inside the container, so the bind-mounted folder must be writable by it.
const bindMountSource = mkdtempSync(join(tmpdir(), "opensearch-"));
chmodSync(bindMountSource, 0o777);

// addOpenSearch — explicit host port
const opensearch = await builder.addOpenSearch("search", { port: 9200 });

// addOpenSearch — defaults
const opensearchWithDefaults = await builder.addOpenSearch("search-defaults");

// withHostPort — fixed host port on the second builder
await opensearchWithDefaults.withHostPort({ port: 19200 });

// withDataVolume — fluent API on an OpenSearch builder
await opensearch.withDataVolume({ name: "opensearch-example-data" });

// withDataBindMount — bind mount on a second OpenSearch builder
await opensearchWithDefaults.withDataBindMount(bindMountSource);

// ---- Property access on OpenSearchResource (ExposeProperties = true) ----
const _primaryEndpoint = await opensearch.primaryEndpoint();
const _host = await opensearch.host();
const _port = await opensearch.port();
const _uri = await opensearch.uriExpression();
const _connectionString = await opensearch.connectionStringExpression();

const _defaultsPrimaryEndpoint = await opensearchWithDefaults.primaryEndpoint();
const _defaultsHost = await opensearchWithDefaults.host();
const _defaultsPort = await opensearchWithDefaults.port();
const _defaultsUri = await opensearchWithDefaults.uriExpression();
const _defaultsConnectionString =
    await opensearchWithDefaults.connectionStringExpression();

await builder.build().run();
