using System;

namespace GAToolkit.EditorTools.Integrations
{
    /// <summary>
    /// Registers an optional third-party integration with the GA Toolkit Integrations window.
    ///
    /// A GA package that has an adapter for a third-party package (COZY, Stylized Water 3, ...)
    /// puts one of these in its Editor assembly. The window finds every registration on its own,
    /// so adding support for a new external package never means editing the window:
    ///
    ///     [assembly: GAIntegration(
    ///         id: "cozy",
    ///         displayName: "COZY: Stylized Weather 3",
    ///         detectAssembly: "DistantLands.Cozy.Runtime",
    ///         define: "GA_COZY",
    ///         enables: "Weather: Cozy adapter")]
    ///
    /// The adapter's asmdef lists the same define under Define Constraints, so the adapter only
    /// compiles once the integration is enabled here.
    /// </summary>
    [AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
    public sealed class GAIntegrationAttribute : Attribute
    {
        /// <summary>Stable key used to remember this integration between sessions.</summary>
        public string Id { get; }

        /// <summary>Name of the third-party package, as shown in the window.</summary>
        public string DisplayName { get; }

        /// <summary>
        /// Name of an assembly (asmdef name) that only exists when the third-party package is
        /// installed. Its presence is how the package is detected, wherever it was imported.
        /// </summary>
        public string DetectAssembly { get; }

        /// <summary>Scripting define symbol that switches the adapter on.</summary>
        public string Define { get; }

        /// <summary>Short description of what enabling adds, e.g. "Weather: Cozy adapter".</summary>
        public string Enables { get; }

        /// <summary>
        /// Optional. Tags the third-party package expects to exist, e.g. COZY's "FX Block Zone".
        /// They are added to the project's Tags while the integration is installed and enabled,
        /// and never removed (scenes may already use them). Set as a named argument:
        /// <c>RequiredTags = new[] { "FX Block Zone" }</c>.
        /// </summary>
        public string[] RequiredTags { get; set; }

        public GAIntegrationAttribute(string id, string displayName, string detectAssembly, string define, string enables)
        {
            Id = id;
            DisplayName = displayName;
            DetectAssembly = detectAssembly;
            Define = define;
            Enables = enables;
        }
    }
}
