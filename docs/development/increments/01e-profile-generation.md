# 01E — Generalized profile generation

A complete profile is generated from a verified tagged Composition and operator-owned generation input. No manual source checkout. Defaults are conveniences, not immutable infrastructure policy. Explicit per-resource overrides take precedence and must refer to discovered resources. The source is still the membership authority.

```json
{
  "environments": [
    {
      "environment": "Production",
      "defaults": {
        "physicalRoot": "D:\\Applications",
        "siteNamePattern": "{profile}-{resource}",
        "applicationPoolPattern": "{resource}-pool",
        "virtualPathPattern": "/",
        "baseAddressPattern": "https://{resource}.example.invalid"
      },
      "overrides": {
        "app-b": {
          "siteName": "Portal",
          "physicalPath": "E:\\Portal",
          "baseAddress": "https://portal.example.invalid"
        }
      }
    }
  ]
}
```

`app-publisher profile generate NAME OWNER/REPO TAG CONFIG [--github-token-stdin] [--apply]`

Preview is default; apply creates a new profile with all selected environment files and complete explicit bindings using the same-volume directory move. Existing profiles are rejected. The JSON is a local operator input, never fetched from the Composition or persisted as a second source of authority; only derived bindings are stored. One or both environments are valid. Patterns support exactly {profile}, {environment} (lowercase), {resource}; override fields are literal. PhysicalRoot defaults to root/resource; no root required when every physical path is explicitly overridden. Shared HTTPS port 443 with distinct hostnames is allowed; no DNS or TLS binding creation, no IIS modification. Existing manual bindings and laboratory provisioning remain separate.

## Modeling report

Raw input is evidence, not an accepted Space. GeneratedProfile is an immutable value with structural equality over Profile, verified Composition and canonically ordered complete DeploymentBindingSets. Existing Spaces own construction and conflict rules. Unknown resources, environments, placeholders, missing values and unsafe/overlapping paths fail. Independent environment/application failures are collected; dependent construction is monadic. GenerateProfile only acquires source and transforms; RegisterGeneratedProfile only persists the full accepted result, no source credentials. Strict JSON reader rejects duplicate and unknown properties, not a generic extensible configuration system. No arbitrary expression evaluation. The operator must keep this file free of secrets. No guarantee of ready IIS targets from generation alone. Tests cover single and dual environment, precedence, equality, HTTPS, invalid/unknown/overlap, deferred preview and create-only registration. CI pending for revision.
