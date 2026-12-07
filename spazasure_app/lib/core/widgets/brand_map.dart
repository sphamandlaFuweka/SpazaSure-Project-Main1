import 'package:flutter/material.dart';
import 'package:flutter_map/flutter_map.dart';
import 'package:latlong2/latlong.dart';
import 'package:spazasure_app/core/geo/south_africa.dart';

/// SpazaSure maps: locked to South Africa and drawn in the brand's navy.
abstract final class BrandMap {
  /// South Africa with a little room around its borders.
  static final bounds = LatLngBounds(
    LatLng(SouthAfrica.bounds.south - 0.6, SouthAfrica.bounds.west - 0.6),
    LatLng(SouthAfrica.bounds.north + 0.5, SouthAfrica.bounds.east + 0.7),
  );

  /// Keeps the middle of the map inside South Africa. (Keeping the whole view inside it made
  /// small maps jump and refuse to zoom out smoothly.)
  static final cameraConstraint = CameraConstraint.containCenter(
    bounds: bounds,
  );

  /// Zoomed out to about the whole country.
  static const minZoom = 4.5;

  /// Drag, pinch, double-tap and fling, but no rotating: a slight twist of two fingers used
  /// to turn the map at an angle.
  static const interaction = InteractionOptions(
    flags: InteractiveFlag.all & ~InteractiveFlag.rotate,
  );

  /// Outside the tiles (never visible inside South Africa): the brand's light blue.
  static const background = Color(0xFFEEF2FF);

  /// Brightness mapped from SpazaSure navy (#25449A) in dark areas to white in light ones:
  /// light land, blue water, navy roads and labels. Same tint as the portal's maps.
  static const _tint = ColorFilter.matrix(<double>[
    0.1818, 0.6116, 0.0617, 0, 37, //
    0.1559, 0.5245, 0.0529, 0, 68, //
    0.0842, 0.2834, 0.0286, 0, 154, //
    0, 0, 0, 1, 0, //
  ]);

  /// OpenStreetMap tiles in the brand tint.
  static TileLayer tiles() => TileLayer(
    urlTemplate: 'https://tile.openstreetmap.org/{z}/{x}/{y}.png',
    userAgentPackageName: 'com.spazasure.spazasure_app',
    tileBuilder: (context, tile, _) =>
        ColorFiltered(colorFilter: _tint, child: tile),
  );
}

/// Floating map buttons, like ride-hailing apps: zoom in and out, where I am, and an optional
/// "show everything" button. Place it in a Stack over the FlutterMap.
class BrandMapControls extends StatelessWidget {
  const BrandMapControls({
    super.key,
    required this.controller,
    this.onLocate,
    this.onFit,
    this.fitTooltip = 'Show all',
  });

  final MapController controller;
  final VoidCallback? onLocate;
  final VoidCallback? onFit;
  final String fitTooltip;

  void _zoom(double by) {
    final camera = controller.camera;
    final zoom = (camera.zoom + by).clamp(
      camera.minZoom ?? BrandMap.minZoom,
      camera.maxZoom ?? 19.0,
    );
    controller.move(camera.center, zoom);
  }

  Widget _button(IconData icon, String tooltip, VoidCallback onTap) => Tooltip(
    message: tooltip,
    child: InkWell(
      onTap: onTap,
      child: SizedBox(
        width: 42,
        height: 42,
        child: Icon(icon, size: 20, color: const Color(0xFF25449A)),
      ),
    ),
  );

  Widget _group(List<Widget> buttons) => Material(
    color: Colors.white,
    elevation: 4,
    shadowColor: Colors.black26,
    borderRadius: BorderRadius.circular(14),
    clipBehavior: Clip.antiAlias,
    child: Column(
      mainAxisSize: MainAxisSize.min,
      children: [
        for (var i = 0; i < buttons.length; i++) ...[
          if (i > 0) const SizedBox(width: 42, child: Divider(height: 1)),
          buttons[i],
        ],
      ],
    ),
  );

  @override
  Widget build(BuildContext context) => Column(
    mainAxisSize: MainAxisSize.min,
    children: [
      _group([
        _button(Icons.add_rounded, 'Zoom in', () => _zoom(1)),
        _button(Icons.remove_rounded, 'Zoom out', () => _zoom(-1)),
      ]),
      if (onLocate != null || onFit != null) ...[
        const SizedBox(height: 10),
        _group([
          if (onLocate != null)
            _button(Icons.my_location_rounded, 'Where I am', onLocate!),
          if (onFit != null)
            _button(Icons.fit_screen_rounded, fitTooltip, onFit!),
        ]),
      ],
    ],
  );
}
