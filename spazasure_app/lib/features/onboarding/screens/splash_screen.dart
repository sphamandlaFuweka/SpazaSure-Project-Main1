import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:spazasure_app/core/widgets/brand_logo.dart';
import 'package:spazasure_app/services/auth_service.dart';

/// The screen people see when SpazaSure opens: the logo and the SPAZASURE wordmark on a
/// light background, with the deep navy curve at the bottom. It fades in once, holds
/// briefly, and goes on to the app (or to sign in).
class SplashScreen extends StatefulWidget {
  const SplashScreen({super.key});

  @override
  State<SplashScreen> createState() => _SplashScreenState();
}

class _SplashScreenState extends State<SplashScreen>
    with SingleTickerProviderStateMixin {
  late final AnimationController _fade = AnimationController(
    vsync: this,
    duration: const Duration(milliseconds: 600),
  )..forward();

  @override
  void initState() {
    super.initState();
    _goOn();
  }

  Future<void> _goOn() async {
    // Work out where to go while the screen shows, and hold it for at least 1.6 s
    final results = await Future.wait([
      Future<void>.delayed(const Duration(milliseconds: 1600)),
      AuthService.isLoggedIn(),
    ]);
    final loggedIn = results[1] as bool;
    final home = loggedIn ? await AuthService.homeRoute() : null;
    if (!mounted) return;
    Navigator.pushReplacementNamed(context, home ?? '/onboarding');
  }

  @override
  void dispose() {
    _fade.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) => AnnotatedRegion<SystemUiOverlayStyle>(
    value: SystemUiOverlayStyle.dark.copyWith(
      statusBarColor: Colors.transparent,
      systemNavigationBarColor: SplashBackground.navy,
      systemNavigationBarIconBrightness: Brightness.light,
    ),
    child: Scaffold(
      backgroundColor: SplashBackground.light,
      body: Stack(
        fit: StackFit.expand,
        children: [
          const SplashBackground(),
          SafeArea(
            child: LayoutBuilder(
              builder: (context, box) {
                final width = box.maxWidth;
                final mark = (width * 0.30).clamp(96.0, 180.0);
                return FadeTransition(
                  opacity: CurvedAnimation(
                    parent: _fade,
                    curve: Curves.easeOut,
                  ),
                  child: Align(
                    // Sits in the light part, above the navy curve
                    alignment: const Alignment(0, -0.28),
                    child: Column(
                      mainAxisSize: MainAxisSize.min,
                      children: [
                        Image.asset(
                          'assets/images/spazasure_logo.png',
                          width: mark,
                          height: mark,
                          fit: BoxFit.contain,
                        ),
                        SizedBox(height: mark * 0.36),
                        SizedBox(
                          width: width * 0.74,
                          child: const FittedBox(
                            fit: BoxFit.scaleDown,
                            child: SpazaSureWordmark(size: 54),
                          ),
                        ),
                      ],
                    ),
                  ),
                );
              },
            ),
          ),
        ],
      ),
    ),
  );
}

/// The light background with soft curves and the deep navy curve across the bottom.
class SplashBackground extends StatelessWidget {
  const SplashBackground({super.key});

  static const light = Color(0xFFF1F1F2);
  static const navy = Color(0xFF130B5E);

  @override
  Widget build(BuildContext context) =>
      const CustomPaint(painter: _SplashBackgroundPainter());
}

class _SplashBackgroundPainter extends CustomPainter {
  const _SplashBackgroundPainter();

  @override
  void paint(Canvas canvas, Size size) {
    final w = size.width;
    final h = size.height;
    canvas.drawRect(
      Offset.zero & size,
      Paint()..color = SplashBackground.light,
    );

    // Soft lighter and darker sweeps across the top, as in the artwork
    canvas.drawPath(
      Path()
        ..moveTo(0, 0)
        ..lineTo(w * 0.62, 0)
        ..quadraticBezierTo(w * 0.15, h * 0.12, 0, h * 0.22)
        ..close(),
      Paint()..color = const Color(0xFFF6F6F7),
    );
    canvas.drawPath(
      Path()
        ..moveTo(w * 0.22, 0)
        ..quadraticBezierTo(w * 0.62, h * 0.20, w, h * 0.24)
        ..lineTo(w, 0)
        ..close(),
      Paint()..color = const Color(0xFFEDEDEE),
    );

    // The navy curve: a wide, gentle arc (its depth follows the screen's width, so it
    // stays shallow on a narrow phone), lowest just right of the middle
    final dip = h * 0.80;
    final top = dip - w * 0.20;
    final navy = Path()
      ..moveTo(0, top)
      ..cubicTo(
        w * 0.30,
        dip + w * 0.06,
        w * 0.62,
        dip + w * 0.06,
        w,
        top - w * 0.02,
      )
      ..lineTo(w, h)
      ..lineTo(0, h)
      ..close();
    canvas.drawPath(
      navy,
      Paint()
        ..shader = const LinearGradient(
          begin: Alignment.topCenter,
          end: Alignment.bottomCenter,
          colors: [Color(0xFF120A5C), Color(0xFF150A6E)],
        ).createShader(Rect.fromLTWH(0, top, w, h - top)),
    );

    // Two brighter dots on the navy
    final dot = Paint()..color = const Color(0xFF1A0C8C);
    canvas.drawCircle(Offset(w * 0.29, h * 0.86), w * 0.026, dot);
    canvas.drawCircle(Offset(w * 0.86, h * 0.995), w * 0.026, dot);
  }

  @override
  bool shouldRepaint(covariant CustomPainter oldDelegate) => false;
}
