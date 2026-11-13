using GAToolkit.EditorTools.Integrations;

// Registers the water module's optional third-party adapters with Tools > GA > Integrations.
// Each define must match the Define Constraints of the adapter's asmdef.

[assembly: GAIntegration(
    id: "stylizedwater3",
    displayName: "Stylized Water 3",
    detectAssembly: "sc.stylizedwater3.runtime",
    define: "GA_STYLIZEDWATER3",
    enables: "Water: Stylized Water 3 adapter (GAToolkit.Water.StylizedWater3)")]
