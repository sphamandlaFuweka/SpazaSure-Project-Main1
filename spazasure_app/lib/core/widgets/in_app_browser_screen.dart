import 'package:flutter/material.dart';
import 'package:spazasure_app/core/constants/app_colors.dart';
import 'package:spazasure_app/core/widgets/brand_app_bar.dart';
import 'package:url_launcher/url_launcher.dart';
import 'package:webview_flutter/webview_flutter.dart';

/// Opens a web page (a news article, a YouTube video, a PDF) inside SpazaSure,
/// so people come straight back to where they were. Links that aren't web pages
/// (email, phone, app links) go to the phone's own apps.
class InAppBrowserScreen extends StatefulWidget {
  final String url;
  final String? title;

  const InAppBrowserScreen({super.key, required this.url, this.title});

  /// Opens [url] in the in-app browser.
  static Future<void> open(BuildContext context, String url, {String? title}) =>
      Navigator.of(context).push(
        MaterialPageRoute(
          builder: (_) => InAppBrowserScreen(url: url, title: title),
        ),
      );

  /// A PDF can't be shown by Android's web view, so it's shown through Google's
  /// document viewer instead.
  static Uri pageFor(String url) {
    final uri = Uri.parse(url);
    if (uri.path.toLowerCase().endsWith('.pdf')) {
      return Uri.https('docs.google.com', '/viewer', {
        'url': url,
        'embedded': 'true',
      });
    }
    return uri;
  }

  @override
  State<InAppBrowserScreen> createState() => _InAppBrowserScreenState();
}

class _InAppBrowserScreenState extends State<InAppBrowserScreen> {
  late final WebViewController _controller;
  int _progress = 0;
  bool _failed = false;
  String? _pageTitle;

  void _set(VoidCallback change) {
    if (mounted) setState(change);
  }

  @override
  void initState() {
    super.initState();
    _controller = WebViewController()
      ..setJavaScriptMode(JavaScriptMode.unrestricted)
      ..setNavigationDelegate(
        NavigationDelegate(
          onProgress: (p) => _set(() => _progress = p),
          onPageStarted: (_) => _set(() => _failed = false),
          onPageFinished: (_) async {
            final title = await _controller.getTitle();
            _set(() {
              _progress = 100;
              if (title != null && title.trim().isNotEmpty) _pageTitle = title;
            });
          },
          onWebResourceError: (error) {
            if (error.isForMainFrame ?? false) _set(() => _failed = true);
          },
          onNavigationRequest: (request) {
            final uri = Uri.tryParse(request.url);
            if (uri == null) return NavigationDecision.prevent;
            if (uri.scheme == 'http' || uri.scheme == 'https') {
              return NavigationDecision.navigate;
            }
            // mailto:, tel:, whatsapp:, intent: and the like
            launchUrl(uri, mode: LaunchMode.externalApplication);
            return NavigationDecision.prevent;
          },
        ),
      )
      ..loadRequest(InAppBrowserScreen.pageFor(widget.url));
  }

  Future<void> _openOutside() =>
      launchUrl(Uri.parse(widget.url), mode: LaunchMode.externalApplication);

  @override
  Widget build(BuildContext context) {
    final host = Uri.tryParse(widget.url)?.host.replaceFirst('www.', '') ?? '';
    return PopScope(
      canPop: false,
      // The phone's back button goes back a page first, then closes
      onPopInvokedWithResult: (didPop, _) async {
        if (didPop) return;
        if (await _controller.canGoBack()) {
          await _controller.goBack();
        } else if (context.mounted) {
          Navigator.of(context).pop();
        }
      },
      child: Scaffold(
        backgroundColor: AppColors.background,
        appBar: BrandAppBar(
          leading: IconButton(
            tooltip: 'Close',
            icon: const Icon(Icons.close_rounded),
            onPressed: () => Navigator.of(context).pop(),
          ),
          title: Column(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              Text(
                _pageTitle ?? widget.title ?? host,
                maxLines: 1,
                overflow: TextOverflow.ellipsis,
                style: const TextStyle(
                  fontSize: 15,
                  fontWeight: FontWeight.w800,
                ),
              ),
              Text(
                host,
                maxLines: 1,
                style: const TextStyle(fontSize: 11, color: Colors.white70),
              ),
            ],
          ),
          actions: [
            IconButton(
              tooltip: 'Reload',
              icon: const Icon(Icons.refresh_rounded),
              onPressed: () => _controller.reload(),
            ),
            IconButton(
              tooltip: 'Open in your browser',
              icon: const Icon(Icons.open_in_new_rounded),
              onPressed: _openOutside,
            ),
          ],
          bottom: _progress < 100
              ? PreferredSize(
                  preferredSize: const Size.fromHeight(3),
                  child: LinearProgressIndicator(
                    value: _progress / 100,
                    minHeight: 3,
                    color: AppColors.accent,
                    backgroundColor: Colors.transparent,
                  ),
                )
              : null,
        ),
        body: _failed
            ? Center(
                child: Padding(
                  padding: const EdgeInsets.all(24),
                  child: Column(
                    mainAxisSize: MainAxisSize.min,
                    children: [
                      const Icon(
                        Icons.wifi_off_rounded,
                        size: 48,
                        color: AppColors.ink3,
                      ),
                      const SizedBox(height: 12),
                      const Text(
                        "This page didn't load. Check your connection and try again.",
                        textAlign: TextAlign.center,
                      ),
                      const SizedBox(height: 16),
                      FilledButton(
                        onPressed: () => _controller.reload(),
                        child: const Text('Try again'),
                      ),
                      TextButton(
                        onPressed: _openOutside,
                        child: const Text('Open in your browser'),
                      ),
                    ],
                  ),
                ),
              )
            : WebViewWidget(controller: _controller),
      ),
    );
  }
}
