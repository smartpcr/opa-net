# OPA test catalog and BDD specifications

**703 scenarios across 30 categories.**

One Markdown catalog and one Gherkin feature per category. IDs match the preceding catalog. Priorities for previously unprioritized categories are proposed. These files specify acceptance behavior; step definitions, fixture generators, exact version-dependent API contracts and execution infrastructure are not included. Some cases are high-level specifications requiring refinement before automation, particularly integration, performance and security cases. No OPA tests were executed.

Pin an OPA release/commit, document supported capabilities, configure SLOs and regression budgets, and use isolated test environments. Gatekeeper and external enforcement tests require separate integration components.

| Category | Count | Markdown | Gherkin |
|---|---:|---|---|
| Rego language | 40 | [Catalog](catalog/01-rego-language.md) | [Feature](features/01-rego-language.feature) |
| Parser | 15 | [Catalog](catalog/02-parser.md) | [Feature](features/02-parser.feature) |
| Compiler | 24 | [Catalog](catalog/03-compiler.md) | [Feature](features/03-compiler.feature) |
| Built-in functions | 43 | [Catalog](catalog/04-built-in-functions.md) | [Feature](features/04-built-in-functions.feature) |
| Policy evaluation engine | 30 | [Catalog](catalog/05-policy-evaluation-engine.md) | [Feature](features/05-policy-evaluation-engine.feature) |
| Policy management | 15 | [Catalog](catalog/06-policy-management.md) | [Feature](features/06-policy-management.feature) |
| Data management | 18 | [Catalog](catalog/07-data-management.md) | [Feature](features/07-data-management.feature) |
| REST API | 33 | [Catalog](catalog/08-rest-api.md) | [Feature](features/08-rest-api.feature) |
| Bundle management | 35 | [Catalog](catalog/09-bundle-management.md) | [Feature](features/09-bundle-management.feature) |
| Discovery | 15 | [Catalog](catalog/10-discovery.md) | [Feature](features/10-discovery.feature) |
| Decision logging | 22 | [Catalog](catalog/11-decision-logging.md) | [Feature](features/11-decision-logging.feature) |
| Status reporting and health | 14 | [Catalog](catalog/12-status-reporting-and-health.md) | [Feature](features/12-status-reporting-and-health.feature) |
| Storage and transactions | 20 | [Catalog](catalog/13-storage-and-transactions.md) | [Feature](features/13-storage-and-transactions.feature) |
| Go SDK | 20 | [Catalog](catalog/14-go-sdk.md) | [Feature](features/14-go-sdk.feature) |
| WebAssembly | 22 | [Catalog](catalog/15-webassembly.md) | [Feature](features/15-webassembly.feature) |
| Command-line interface | 26 | [Catalog](catalog/16-command-line-interface.md) | [Feature](features/16-command-line-interface.feature) |
| Policy testing framework | 22 | [Catalog](catalog/17-policy-testing-framework.md) | [Feature](features/17-policy-testing-framework.feature) |
| Security | 30 | [Catalog](catalog/18-security.md) | [Feature](features/18-security.feature) |
| Concurrency | 15 | [Catalog](catalog/19-concurrency.md) | [Feature](features/19-concurrency.feature) |
| Reliability and fault injection | 25 | [Catalog](catalog/20-reliability-and-fault-injection.md) | [Feature](features/20-reliability-and-fault-injection.feature) |
| High availability | 16 | [Catalog](catalog/21-high-availability.md) | [Feature](features/21-high-availability.feature) |
| Performance | 25 | [Catalog](catalog/22-performance.md) | [Feature](features/22-performance.feature) |
| Scalability | 15 | [Catalog](catalog/23-scalability.md) | [Feature](features/23-scalability.feature) |
| Observability | 22 | [Catalog](catalog/24-observability.md) | [Feature](features/24-observability.feature) |
| Compatibility | 18 | [Catalog](catalog/25-compatibility.md) | [Feature](features/25-compatibility.feature) |
| Deployment lifecycle | 20 | [Catalog](catalog/26-deployment-lifecycle.md) | [Feature](features/26-deployment-lifecycle.feature) |
| Kubernetes integration | 30 | [Catalog](catalog/27-kubernetes-integration.md) | [Feature](features/27-kubernetes-integration.feature) |
| Application and authorization integration | 35 | [Catalog](catalog/28-application-and-authorization-integration.md) | [Feature](features/28-application-and-authorization-integration.feature) |
| Extensibility and plugins | 18 | [Catalog](catalog/29-extensibility-and-plugins.md) | [Feature](features/29-extensibility-and-plugins.feature) |
| Fuzz and regression testing | 20 | [Catalog](catalog/30-fuzz-and-regression-testing.md) | [Feature](features/30-fuzz-and-regression-testing.feature) |
