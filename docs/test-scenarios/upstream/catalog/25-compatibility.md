# TS-25 — Compatibility

**BDD:** [Feature file](../features/25-compatibility.feature)  
**Scenario count:** 18

These are proposed acceptance tests, not a claim of existing upstream coverage. Pin the OPA version before implementation.

| ID | Priority | Scenario |
|---|---|---|
| CPT-001 | P0 | Linux AMD64 |
| CPT-002 | P0 | Linux ARM64 |
| CPT-003 | P0 | Windows AMD64 |
| CPT-004 | P1 | macOS AMD64 |
| CPT-005 | P1 | macOS ARM64 |
| CPT-006 | P0 | Supported Go compiler versions |
| CPT-007 | P1 | Rego v0 compatibility mode |
| CPT-008 | P0 | Rego v1 policies |
| CPT-009 | P1 | Mixed-version policy modules |
| CPT-010 | P0 | Previous-version policy bundles |
| CPT-011 | P0 | REST API backward compatibility |
| CPT-012 | P0 | Go SDK backward compatibility |
| CPT-013 | P0 | Wasm ABI compatibility |
| CPT-014 | P1 | Built-in capability compatibility |
| CPT-015 | P0 | Configuration compatibility across upgrades |
| CPT-016 | P0 | JSON and YAML interoperability |
| CPT-017 | P1 | Cross-platform path handling |
| CPT-018 | P1 | UTF-8 and Unicode interoperability |

### CPT-001 — Linux AMD64
- **Given:** a pinned OPA revision and reference corpus of allow, deny and undefined decisions
- **When:** run the corpus under Linux AMD64
- **Then:** supported combinations return equivalent decisions and unsupported combinations fail explicitly

### CPT-002 — Linux ARM64
- **Given:** a pinned OPA revision and reference corpus of allow, deny and undefined decisions
- **When:** run the corpus under Linux ARM64
- **Then:** supported combinations return equivalent decisions and unsupported combinations fail explicitly

### CPT-003 — Windows AMD64
- **Given:** a pinned OPA revision and reference corpus of allow, deny and undefined decisions
- **When:** run the corpus under Windows AMD64
- **Then:** supported combinations return equivalent decisions and unsupported combinations fail explicitly

### CPT-004 — macOS AMD64
- **Given:** a pinned OPA revision and reference corpus of allow, deny and undefined decisions
- **When:** run the corpus under macOS AMD64
- **Then:** supported combinations return equivalent decisions and unsupported combinations fail explicitly

### CPT-005 — macOS ARM64
- **Given:** a pinned OPA revision and reference corpus of allow, deny and undefined decisions
- **When:** run the corpus under macOS ARM64
- **Then:** supported combinations return equivalent decisions and unsupported combinations fail explicitly

### CPT-006 — Supported Go compiler versions
- **Given:** a pinned OPA revision and reference corpus of allow, deny and undefined decisions
- **When:** run the corpus under Supported Go compiler versions
- **Then:** supported combinations return equivalent decisions and unsupported combinations fail explicitly

### CPT-007 — Rego v0 compatibility mode
- **Given:** a pinned OPA revision and reference corpus of allow, deny and undefined decisions
- **When:** run the corpus under Rego v0 compatibility mode
- **Then:** supported combinations return equivalent decisions and unsupported combinations fail explicitly

### CPT-008 — Rego v1 policies
- **Given:** a pinned OPA revision and reference corpus of allow, deny and undefined decisions
- **When:** run the corpus under Rego v1 policies
- **Then:** supported combinations return equivalent decisions and unsupported combinations fail explicitly

### CPT-009 — Mixed-version policy modules
- **Given:** a pinned OPA revision and reference corpus of allow, deny and undefined decisions
- **When:** run the corpus under Mixed-version policy modules
- **Then:** supported combinations return equivalent decisions and unsupported combinations fail explicitly

### CPT-010 — Previous-version policy bundles
- **Given:** a pinned OPA revision and reference corpus of allow, deny and undefined decisions
- **When:** run the corpus under Previous-version policy bundles
- **Then:** supported combinations return equivalent decisions and unsupported combinations fail explicitly

### CPT-011 — REST API backward compatibility
- **Given:** a pinned OPA revision and reference corpus of allow, deny and undefined decisions
- **When:** run the corpus under REST API backward compatibility
- **Then:** supported combinations return equivalent decisions and unsupported combinations fail explicitly

### CPT-012 — Go SDK backward compatibility
- **Given:** a pinned OPA revision and reference corpus of allow, deny and undefined decisions
- **When:** run the corpus under Go SDK backward compatibility
- **Then:** supported combinations return equivalent decisions and unsupported combinations fail explicitly

### CPT-013 — Wasm ABI compatibility
- **Given:** a pinned OPA revision and reference corpus of allow, deny and undefined decisions
- **When:** run the corpus under Wasm ABI compatibility
- **Then:** supported combinations return equivalent decisions and unsupported combinations fail explicitly

### CPT-014 — Built-in capability compatibility
- **Given:** a pinned OPA revision and reference corpus of allow, deny and undefined decisions
- **When:** run the corpus under Built-in capability compatibility
- **Then:** supported combinations return equivalent decisions and unsupported combinations fail explicitly

### CPT-015 — Configuration compatibility across upgrades
- **Given:** a pinned OPA revision and reference corpus of allow, deny and undefined decisions
- **When:** run the corpus under Configuration compatibility across upgrades
- **Then:** supported combinations return equivalent decisions and unsupported combinations fail explicitly

### CPT-016 — JSON and YAML interoperability
- **Given:** a pinned OPA revision and reference corpus of allow, deny and undefined decisions
- **When:** run the corpus under JSON and YAML interoperability
- **Then:** supported combinations return equivalent decisions and unsupported combinations fail explicitly

### CPT-017 — Cross-platform path handling
- **Given:** a pinned OPA revision and reference corpus of allow, deny and undefined decisions
- **When:** run the corpus under Cross-platform path handling
- **Then:** supported combinations return equivalent decisions and unsupported combinations fail explicitly

### CPT-018 — UTF-8 and Unicode interoperability
- **Given:** a pinned OPA revision and reference corpus of allow, deny and undefined decisions
- **When:** run the corpus under UTF-8 and Unicode interoperability
- **Then:** supported combinations return equivalent decisions and unsupported combinations fail explicitly
