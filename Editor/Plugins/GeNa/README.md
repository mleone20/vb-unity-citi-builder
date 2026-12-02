# GeNa Pro road engine

This optional adapter exposes GeNa Pro in the existing **Motore strade** selector.
It does not replace or modify City Builder's logical road-network generation.

## Usage

1. Generate or edit the City Builder road network as usual.
2. In the City Builder window select **GeNa Pro Roads** under **Motore strade**.
3. Adjust the GeNa options and click **Genera Mesh Strade**.

The generated GeNa output is placed below the active `CityManager` in
`Generated Roads (GeNa Pro)`. The adapter creates one child spline for each City
Builder `RoadProfile`. Each mapping can select its own `GeNaRoadProfile`, width,
intersection, collider, ground, shadow and terrain-extension properties.
Endpoints with the same City Builder node ID reuse one GeNa node inside their
profile spline, so same-type junctions remain connected.
At junctions that combine different road profiles, the adapter leaves every
profile-specific spline continuous and overlays a compact junction surface.
The surface uses GeNa's intersection material from the dominant road profile,
covering incompatible spline ends without introducing visible end caps.
Straight segments produce one GeNa curve. Cubic City Builder roads preserve
their original control points instead of being rebuilt from many small curves.
Roundabout nodes become circular spline rings connected to their approaches.

The adapter attaches `GeNaRoadExtension`, applies its road settings, refreshes
GeNa's node-to-curve cache and then calls `Smooth()` before `UpdateSpline()` so
consecutive curves have continuous tangents and do not leave visible seams
along bends. Explicit Bezier handles and roundabout arc handles are restored
after smoothing, and intersection tangents can be levelled through the engine
settings. This keeps the spline editable and leaves GeNa responsible for the
generated road and intersection meshes.

Generation is transactional: the previous output is removed only after GeNa has
produced valid meshes. Settings are serialized on the active `CityManager`, and
a GeNa road profile can be assigned without introducing a hard assembly
dependency. Optional Carve, Clear Trees, Clear Details, Clear Colliders and
Terrain Texture extensions can be attached to the spline. They are not executed
automatically; terrain modifications remain an explicit action in GeNa.

The engine panel also exposes mapping controls plus Bake and Unbake actions for
all generated profile splines. Clearing or replacing a
generated network asks the attached road extension to remove its baked output,
so GeNa meshes moved outside the spline hierarchy are not left orphaned.

Switching back to **City Builder Surface Mesher** restores the original workflow.

GeNa supports one road profile and width per spline, which is why the adapter
groups the City Builder segments by profile. Mixed-profile junction surfaces
use the profile with the highest `RoadHierarchyLevel` (and then the widest road
as a tie-breaker), while every underlying road remains geometrically unchanged.

The bridge intentionally uses runtime type discovery. This avoids a hard assembly
dependency on GeNa, so BSCCityBuilder continues compiling when GeNa is absent.
