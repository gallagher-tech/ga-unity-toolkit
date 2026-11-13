using GAToolkit.EditorTools.Integrations;

// Registers the weather module's optional third-party adapters with Tools > GA > Integrations.
// Each define must match the Define Constraints of the adapter's asmdef.

[assembly: GAIntegration(
    id: "cozy",
    displayName: "COZY: Stylized Weather 3",
    detectAssembly: "DistantLands.Cozy.Runtime",
    define: "GA_COZY",
    enables: "Weather: Cozy adapter (GAToolkit.Weather.Cozy)",
    // COZY's weather sphere looks up this tag on start and logs an error if it is missing.
    RequiredTags = new[] { "FX Block Zone" })]
