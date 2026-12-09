# Typed module settings

Modules can opt in during `Configure`:

```csharp
builder.AddSettings<MySettings>(1,
    new Dictionary<int, Func<JsonObject, JsonObject>>
    {
        [0] = value =>
        {
            value["Name"] = value["OldName"]?.DeepClone();
            value.Remove("OldName");
            return value;
        }
    },
    settings =>
    {
        if (settings.Count < 1)
        {
            throw new ValidationException("Count must be positive.");
        }
    });
```

The schema deserializes the model with case-insensitive property names and checks DataAnnotations, `IValidatableObject`, and the optional validator. Migrations and validators must be pure: perform no external writes. Serializer metadata belongs to the module generation and is released during unload.

The host reserves `$schemaVersion`, `$state`, and `$resources` in the JSON object. Unversioned existing JSON has version zero. Migration N produces version N+1; every required step must exist. Future versions are rejected. Blank new settings use the current model defaults and must pass validation. Validated settings serialize model defaults and the current version; put configuration that must survive normalization in the model. Host state and resource metadata survive migration and configuration edits.

The server validates schemas on activation and before saving edits for registered module generations. Failed validation or migration publishes no new configuration and writes no migrated settings. Activation persists successful migrations when a database settings record exists. An unloaded module has no retained schema or module types; its settings are validated on the next activation. Modules without `AddSettings` keep the existing `Read<T>()` and JSON behavior.
