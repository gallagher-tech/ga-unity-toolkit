using System.Runtime.CompilerServices;

// GAToolkit.Water: the water core. Never references GAToolkit.Weather, so water works without
// weather. The weather-water bridge may use internal helpers once the WaterManager exists.
[assembly: InternalsVisibleTo("GAToolkit.Weather.Water")]
