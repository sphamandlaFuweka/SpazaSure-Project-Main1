import 'dart:convert';

import 'package:flutter/material.dart';
import 'package:intl/intl.dart';
import 'package:shared_preferences/shared_preferences.dart';
import 'package:spazasure_app/services/api_service.dart';
import 'package:spazasure_app/core/constants/app_colors.dart';
import 'package:spazasure_app/core/i18n/app_language.dart';
import 'package:spazasure_app/core/widgets/brand_app_bar.dart';
import 'package:spazasure_app/core/widgets/in_app_browser_screen.dart';

class NewsScreen extends StatefulWidget {
  const NewsScreen({super.key});

  @override
  State<NewsScreen> createState() => _NewsScreenState();
}

class _NewsScreenState extends State<NewsScreen> {
  static const _cacheKey = 'news_v1';

  final TextEditingController _searchController = TextEditingController();
  String _query = '';

  /// The stories shown: the latest from SpazaSure, the last ones loaded when offline, or the
  /// ones built into the app before anything has loaded.
  List<_NewsArticle> _all = _articles;
  bool _refreshing = false;
  DateTime? _updatedAt;
  bool _offline = false;

  @override
  void initState() {
    super.initState();
    _loadCached().then((_) => _refresh());
  }

  Future<void> _loadCached() async {
    try {
      final prefs = await SharedPreferences.getInstance();
      final raw = prefs.getString(_cacheKey);
      if (raw == null) return;
      final cached = jsonDecode(raw) as Map<String, dynamic>;
      final items = _NewsArticle.listFromJson(cached['items']);
      if (items.isEmpty || !mounted) return;
      setState(() {
        _all = items;
        _updatedAt = DateTime.tryParse('${cached['at']}');
      });
    } catch (_) {}
  }

  /// Gets the latest stories. Pull down on the list to run it again.
  Future<void> _refresh() async {
    if (_refreshing) return;
    setState(() => _refreshing = true);
    try {
      final res = await ApiService.get('/public/news');
      final data = res['data'] as Map<String, dynamic>? ?? const {};
      final items = _NewsArticle.listFromJson(data['items']);
      final now = DateTime.now();
      if (items.isNotEmpty) {
        final prefs = await SharedPreferences.getInstance();
        await prefs.setString(
          _cacheKey,
          jsonEncode({'items': data['items'], 'at': now.toIso8601String()}),
        );
      }
      if (!mounted) return;
      setState(() {
        if (items.isNotEmpty) _all = items;
        _updatedAt = now;
        _offline = false;
      });
    } catch (_) {
      if (mounted) setState(() => _offline = true);
    } finally {
      if (mounted) setState(() => _refreshing = false);
    }
  }

  String get _statusLine {
    if (_offline) {
      return 'Offline. Showing the stories loaded last. Pull down to try again.';
    }
    final at = _updatedAt;
    if (at == null) return 'Pull down to check for the latest stories.';
    return 'Updated ${DateFormat('d MMM, HH:mm').format(at)}. Pull down to refresh.';
  }

  List<_NewsArticle> get _filteredArticles {
    final query = _query.trim().toLowerCase();
    if (query.isEmpty) return _all;
    return _all
        .where(
          (article) =>
              article.category.toLowerCase().contains(query) ||
              article.date.toLowerCase().contains(query) ||
              article.title.toLowerCase().contains(query) ||
              article.summary.toLowerCase().contains(query) ||
              article.source.toLowerCase().contains(query),
        )
        .toList();
  }

  @override
  void dispose() {
    _searchController.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) => Scaffold(
    backgroundColor: AppColors.background,
    appBar: BrandAppBar(title: Text(tr('nav.news'))),
    body: Column(
      children: [
        Padding(
          padding: const EdgeInsets.fromLTRB(18, 18, 18, 12),
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              Text(
                'Know what’s behind the label.',
                style: Theme.of(context).textTheme.headlineSmall?.copyWith(
                  color: AppColors.textPrimary,
                  fontWeight: FontWeight.w900,
                ),
              ),
              const SizedBox(height: 6),
              Text(
                'South African coverage on illicit trade, counterfeit goods '
                'and food safety, chosen by the SpazaSure team.',
                style: Theme.of(context).textTheme.bodyMedium?.copyWith(
                  color: AppColors.textSecondary,
                  height: 1.4,
                ),
              ),
              const SizedBox(height: 6),
              Row(
                children: [
                  if (_refreshing)
                    const Padding(
                      padding: EdgeInsets.only(right: 8),
                      child: SizedBox(
                        width: 12,
                        height: 12,
                        child: CircularProgressIndicator(strokeWidth: 2),
                      ),
                    )
                  else
                    Icon(
                      _offline
                          ? Icons.cloud_off_rounded
                          : Icons.refresh_rounded,
                      size: 14,
                      color: AppColors.textHint,
                    ),
                  if (!_refreshing) const SizedBox(width: 6),
                  Expanded(
                    child: Text(
                      _refreshing
                          ? 'Checking for the latest stories...'
                          : _statusLine,
                      style: Theme.of(context).textTheme.bodySmall?.copyWith(
                        color: AppColors.textHint,
                      ),
                    ),
                  ),
                ],
              ),
              const SizedBox(height: 14),
              TextField(
                controller: _searchController,
                onChanged: (value) => setState(() => _query = value),
                decoration: InputDecoration(
                  hintText: 'Search coverage',
                  prefixIcon: const Icon(Icons.search_rounded),
                  suffixIcon: _query.isEmpty
                      ? null
                      : IconButton(
                          tooltip: 'Clear search',
                          icon: const Icon(Icons.close_rounded),
                          onPressed: () {
                            _searchController.clear();
                            setState(() => _query = '');
                          },
                        ),
                  filled: true,
                  fillColor: AppColors.surface,
                  border: OutlineInputBorder(
                    borderRadius: BorderRadius.circular(16),
                    borderSide: BorderSide.none,
                  ),
                  enabledBorder: OutlineInputBorder(
                    borderRadius: BorderRadius.circular(16),
                    borderSide: const BorderSide(color: AppColors.primaryTint),
                  ),
                  focusedBorder: OutlineInputBorder(
                    borderRadius: BorderRadius.circular(16),
                    borderSide: const BorderSide(color: AppColors.primary),
                  ),
                ),
              ),
            ],
          ),
        ),
        Expanded(
          child: RefreshIndicator(
            onRefresh: _refresh,
            child: _filteredArticles.isEmpty
                ? ListView(
                    physics: const AlwaysScrollableScrollPhysics(),
                    padding: const EdgeInsets.all(24),
                    children: [
                      Text(
                        'No coverage matches “${_searchController.text}”.',
                        textAlign: TextAlign.center,
                        style: Theme.of(context).textTheme.bodyLarge?.copyWith(
                          color: AppColors.textSecondary,
                        ),
                      ),
                    ],
                  )
                : ListView(
                    physics: const AlwaysScrollableScrollPhysics(),
                    padding: const EdgeInsets.fromLTRB(18, 0, 18, 24),
                    children: [
                      const _ContextNote(),
                      const SizedBox(height: 12),
                      for (final article in _filteredArticles) ...[
                        _NewsArticleCard(article: article),
                        const SizedBox(height: 12),
                      ],
                      const _SafetyNote(),
                    ],
                  ),
          ),
        ),
      ],
    ),
  );
}

class _NewsArticleCard extends StatelessWidget {
  final _NewsArticle article;

  const _NewsArticleCard({required this.article});

  // The whole card opens the full story
  @override
  Widget build(BuildContext context) => Material(
    color: AppColors.surface,
    borderRadius: BorderRadius.circular(20),
    child: InkWell(
      borderRadius: BorderRadius.circular(20),
      onTap: () => Navigator.of(
        context,
      ).push(MaterialPageRoute(builder: (_) => _NewsArticleScreen(article))),
      child: _card(context),
    ),
  );

  Widget _card(BuildContext context) => Container(
    padding: const EdgeInsets.all(16),
    decoration: BoxDecoration(
      borderRadius: BorderRadius.circular(20),
      border: Border.all(color: AppColors.primaryTint),
      boxShadow: [
        BoxShadow(
          color: AppColors.primary.withValues(alpha: 0.04),
          blurRadius: 12,
          offset: const Offset(0, 4),
        ),
      ],
    ),
    child: Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        if (article.video case final video?) ...[
          _VideoThumbnail(link: video, height: 150),
          const SizedBox(height: 12),
        ],
        Wrap(
          spacing: 8,
          runSpacing: 6,
          crossAxisAlignment: WrapCrossAlignment.center,
          children: [
            Container(
              padding: const EdgeInsets.symmetric(horizontal: 9, vertical: 5),
              decoration: BoxDecoration(
                color: AppColors.primaryTint,
                borderRadius: BorderRadius.circular(20),
              ),
              child: Text(
                article.category,
                style: Theme.of(context).textTheme.labelSmall?.copyWith(
                  color: AppColors.primary,
                  fontWeight: FontWeight.w800,
                ),
              ),
            ),
            Text(
              article.date,
              style: Theme.of(
                context,
              ).textTheme.labelMedium?.copyWith(color: AppColors.ink2),
            ),
          ],
        ),
        const SizedBox(height: 10),
        Text(
          article.title,
          style: Theme.of(context).textTheme.titleMedium?.copyWith(
            color: AppColors.textPrimary,
            fontWeight: FontWeight.w900,
            height: 1.25,
          ),
        ),
        const SizedBox(height: 8),
        Text(
          article.summary,
          style: Theme.of(
            context,
          ).textTheme.bodyMedium?.copyWith(color: AppColors.ink, height: 1.5),
        ),
        const SizedBox(height: 12),
        Row(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            const Icon(Icons.article_outlined, size: 16, color: AppColors.ink3),
            const SizedBox(width: 6),
            Expanded(
              child: Text(
                'Source: ${article.source}',
                style: Theme.of(context).textTheme.labelMedium?.copyWith(
                  color: AppColors.ink2,
                  fontWeight: FontWeight.w700,
                ),
              ),
            ),
            if (article.links.isNotEmpty)
              Text(
                article.video != null && article.links.length == 1
                    ? 'Watch ›'
                    : 'Read more ›',
                style: Theme.of(context).textTheme.labelMedium?.copyWith(
                  color: AppColors.primary,
                  fontWeight: FontWeight.w900,
                ),
              ),
          ],
        ),
      ],
    ),
  );
}

class _ContextNote extends StatelessWidget {
  const _ContextNote();

  @override
  Widget build(BuildContext context) => Container(
    padding: const EdgeInsets.all(14),
    decoration: BoxDecoration(
      color: AppColors.accentTint,
      borderRadius: BorderRadius.circular(16),
      border: Border.all(color: AppColors.accent.withValues(alpha: 0.35)),
    ),
    child: Row(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        const Icon(
          Icons.info_outline_rounded,
          color: AppColors.primary,
          size: 20,
        ),
        const SizedBox(width: 10),
        Expanded(
          child: Text(
            'Figures come from different dates and provinces. Early Gauteng '
            'and later national updates have different scopes and should not '
            'be combined.',
            style: Theme.of(context).textTheme.bodySmall?.copyWith(
              color: AppColors.textPrimary,
              height: 1.45,
              fontWeight: FontWeight.w600,
            ),
          ),
        ),
      ],
    ),
  );
}

class _SafetyNote extends StatelessWidget {
  const _SafetyNote();

  @override
  Widget build(BuildContext context) => Container(
    padding: const EdgeInsets.all(16),
    decoration: BoxDecoration(
      color: AppColors.secondaryTint,
      borderRadius: BorderRadius.circular(18),
    ),
    child: Row(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        const Icon(
          Icons.health_and_safety_outlined,
          color: AppColors.secondary,
        ),
        const SizedBox(width: 10),
        Expanded(
          child: Text(
            'Unsure about a product? Don’t consume anything you suspect is '
            'unsafe. Keep its packaging and proof of purchase if safe, and '
            'seek medical help if someone becomes unwell.',
            style: Theme.of(context).textTheme.bodySmall?.copyWith(
              color: AppColors.textPrimary,
              height: 1.45,
            ),
          ),
        ),
      ],
    ),
  );
}

/// A link from a story to where it was published: an article, a PDF or a video.
class _NewsLink {
  final String label;
  final String url;

  const _NewsLink(this.label, this.url);

  static _NewsLink? fromJson(dynamic j) {
    if (j is! Map) return null;
    final label = '${j['label'] ?? ''}'.trim();
    final url = '${j['url'] ?? ''}'.trim();
    if (label.isEmpty || !url.startsWith('https://')) return null;
    return _NewsLink(label, url);
  }

  /// The YouTube video's id, or null when the link isn't a YouTube video.
  String? get youtubeId {
    final uri = Uri.tryParse(url);
    if (uri == null) return null;
    if (uri.host.contains('youtube.com')) return uri.queryParameters['v'];
    if (uri.host == 'youtu.be' && uri.pathSegments.isNotEmpty) {
      return uri.pathSegments.first;
    }
    return null;
  }

  bool get isVideo => youtubeId != null;
  bool get isPdf =>
      Uri.tryParse(url)?.path.toLowerCase().endsWith('.pdf') ?? false;

  IconData get icon => isVideo
      ? Icons.play_circle_fill_rounded
      : isPdf
      ? Icons.picture_as_pdf_rounded
      : Icons.article_rounded;
}

class _NewsArticle {
  final String category;
  final String date;
  final String title;
  final String summary;
  final String source;
  final List<_NewsLink> links;

  /// Longer text for the story's own page, when SpazaSure wrote one
  final String? body;

  const _NewsArticle({
    required this.category,
    required this.date,
    required this.title,
    required this.summary,
    required this.source,
    this.links = const [],
    this.body,
  });

  /// A story from the server; its date ("2026-09-03") is shown as "3 September 2026".
  static _NewsArticle? fromJson(dynamic j) {
    if (j is! Map) return null;
    final title = '${j['title'] ?? ''}'.trim();
    if (title.isEmpty) return null;
    final day = DateTime.tryParse('${j['date'] ?? ''}');
    final body = '${j['body'] ?? ''}'.trim();
    return _NewsArticle(
      category: '${j['category'] ?? 'News'}',
      date: day == null ? '' : DateFormat('d MMMM yyyy').format(day),
      title: title,
      summary: '${j['summary'] ?? ''}',
      source: '${j['source'] ?? ''}',
      body: body.isEmpty ? null : body,
      links: [
        for (final l in (j['links'] as List? ?? const []))
          ?_NewsLink.fromJson(l),
      ],
    );
  }

  static List<_NewsArticle> listFromJson(dynamic items) => [
    for (final j in (items as List? ?? const [])) ?_NewsArticle.fromJson(j),
  ];

  /// The first video, shown as the story's picture.
  _NewsLink? get video => links.where((l) => l.isVideo).firstOrNull;
}

/// The whole story: its videos, what it says, and links to read it in full,
/// all opened inside SpazaSure.
class _NewsArticleScreen extends StatelessWidget {
  final _NewsArticle article;

  const _NewsArticleScreen(this.article);

  @override
  Widget build(BuildContext context) {
    final text = Theme.of(context).textTheme;
    final videos = article.links.where((l) => l.isVideo).toList();
    final reads = article.links.where((l) => !l.isVideo).toList();
    return Scaffold(
      backgroundColor: AppColors.background,
      appBar: BrandAppBar(title: Text(tr('nav.news'))),
      body: ListView(
        padding: const EdgeInsets.fromLTRB(18, 18, 18, 32),
        children: [
          Wrap(
            spacing: 8,
            runSpacing: 6,
            crossAxisAlignment: WrapCrossAlignment.center,
            children: [
              _CategoryChip(article.category),
              Text(
                article.date,
                style: text.labelMedium?.copyWith(color: AppColors.ink2),
              ),
            ],
          ),
          const SizedBox(height: 12),
          Text(
            article.title,
            style: text.headlineSmall?.copyWith(
              color: AppColors.textPrimary,
              fontWeight: FontWeight.w900,
              height: 1.2,
            ),
          ),
          const SizedBox(height: 16),
          for (final video in videos) ...[
            _VideoThumbnail(link: video, height: 200),
            const SizedBox(height: 12),
          ],
          Text(
            article.summary,
            style: text.bodyLarge?.copyWith(color: AppColors.ink, height: 1.6),
          ),
          if (article.body != null) ...[
            const SizedBox(height: 12),
            SelectableText(
              article.body!,
              style: text.bodyLarge?.copyWith(
                color: AppColors.ink,
                height: 1.6,
              ),
            ),
          ],
          const SizedBox(height: 14),
          Row(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              const Icon(
                Icons.article_outlined,
                size: 16,
                color: AppColors.ink3,
              ),
              const SizedBox(width: 6),
              Expanded(
                child: Text(
                  'Source: ${article.source}',
                  style: text.labelMedium?.copyWith(
                    color: AppColors.ink2,
                    fontWeight: FontWeight.w700,
                  ),
                ),
              ),
            ],
          ),
          if (article.links.isNotEmpty) ...[
            const SizedBox(height: 22),
            Text(
              'Read or watch the full story',
              style: text.titleSmall?.copyWith(fontWeight: FontWeight.w900),
            ),
            const SizedBox(height: 10),
            for (final link in [...reads, ...videos]) ...[
              _LinkButton(link: link),
              const SizedBox(height: 8),
            ],
            const SizedBox(height: 4),
            Text(
              'Stories open inside SpazaSure. Tap ✕ at the top to come back.',
              style: text.bodySmall?.copyWith(color: AppColors.ink3),
            ),
          ],
        ],
      ),
    );
  }
}

class _CategoryChip extends StatelessWidget {
  final String label;
  const _CategoryChip(this.label);

  @override
  Widget build(BuildContext context) => Container(
    padding: const EdgeInsets.symmetric(horizontal: 9, vertical: 5),
    decoration: BoxDecoration(
      color: AppColors.primaryTint,
      borderRadius: BorderRadius.circular(20),
    ),
    child: Text(
      label,
      style: Theme.of(context).textTheme.labelSmall?.copyWith(
        color: AppColors.primary,
        fontWeight: FontWeight.w800,
      ),
    ),
  );
}

/// The video's YouTube picture with a play button; tapping plays it in the app.
class _VideoThumbnail extends StatelessWidget {
  final _NewsLink link;
  final double height;
  const _VideoThumbnail({required this.link, required this.height});

  @override
  Widget build(BuildContext context) => Semantics(
    button: true,
    label: link.label,
    child: GestureDetector(
      onTap: () =>
          InAppBrowserScreen.open(context, link.url, title: link.label),
      child: ClipRRect(
        borderRadius: BorderRadius.circular(16),
        child: SizedBox(
          height: height,
          width: double.infinity,
          child: Stack(
            fit: StackFit.expand,
            children: [
              Image.network(
                'https://img.youtube.com/vi/${link.youtubeId}/hqdefault.jpg',
                fit: BoxFit.cover,
                errorBuilder: (_, __, ___) =>
                    Container(color: AppColors.primaryDark),
              ),
              Container(color: Colors.black.withValues(alpha: 0.25)),
              const Center(
                child: Icon(
                  Icons.play_circle_fill_rounded,
                  color: Colors.white,
                  size: 64,
                ),
              ),
              Positioned(
                left: 12,
                bottom: 10,
                right: 12,
                child: Text(
                  link.label,
                  maxLines: 1,
                  overflow: TextOverflow.ellipsis,
                  style: const TextStyle(
                    color: Colors.white,
                    fontWeight: FontWeight.w800,
                  ),
                ),
              ),
            ],
          ),
        ),
      ),
    ),
  );
}

class _LinkButton extends StatelessWidget {
  final _NewsLink link;
  const _LinkButton({required this.link});

  @override
  Widget build(BuildContext context) => OutlinedButton(
    onPressed: () =>
        InAppBrowserScreen.open(context, link.url, title: link.label),
    style: OutlinedButton.styleFrom(
      padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 12),
      alignment: Alignment.centerLeft,
      shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(14)),
    ),
    child: Row(
      children: [
        Icon(link.icon, color: AppColors.primary),
        const SizedBox(width: 10),
        Expanded(
          child: Text(
            link.label,
            style: const TextStyle(fontWeight: FontWeight.w800),
          ),
        ),
        const Icon(Icons.chevron_right_rounded, color: AppColors.ink3),
      ],
    ),
  );
}

const _articles = <_NewsArticle>[
  _NewsArticle(
    category: 'Research report',
    date: '3 September 2026',
    title: 'ECMX study estimates illicit trade across 12 sectors',
    summary:
        'A Your Choice Has Power release summarizes an Econometrix estimate '
        'of R280 billion in illicit trade across 12 sectors. This is an '
        'industry-commissioned estimate of illicit trade broadly, not an '
        'official measure or a counterfeit-goods-only figure.',
    source: 'Your Choice Has Power; Econometrix',
    links: [
      _NewsLink(
        'Read the release',
        'https://ychp.co.za/assets/press-releases/CGCSA-ECMX-Illicit-Trade-Study-press-release-03-09-2026.pdf',
      ),
      _NewsLink(
        'Open the report',
        'https://ychp.co.za/assets/press-releases/Impact-of-Illicit-Trade-ECMX-28-AUG-2026.pdf',
      ),
    ],
  ),
  _NewsArticle(
    category: 'South African video report',
    date: '17 July 2026',
    title: 'SABC revisits spaza-shop enforcement after the food-safety probe',
    summary:
        'SABC News interviews Vusumuzi Dlamini about spaza-shop operators '
        'and enforcement systems in connection with the 2024 food-poisoning '
        'incidents.',
    source: 'SABC News',
    links: [
      _NewsLink(
        'Watch the SABC interview',
        'https://www.youtube.com/watch?v=bW7NTC5DuUM',
      ),
    ],
  ),
  _NewsArticle(
    category: 'Policy update',
    date: '15 May 2026',
    title: 'South Africa bans agricultural remedies containing terbufos',
    summary:
        'A prohibition published in the Government Gazette on 8 May bars '
        'the sale, use and other handling of agricultural remedies containing '
        'terbufos. Reporting notes that the exact exposure pathway in the '
        '2024 Naledi deaths remained uncertain.',
    source: 'Mail & Guardian; Department of Health advisory',
    links: [
      _NewsLink(
        'Read Mail & Guardian',
        'https://mg.co.za/the-green-guardian/2026-05-15-agriculture-minister-bans-toxic-pesticide-tied-to-soweto-child-deaths/',
      ),
      _NewsLink(
        'Open the health advisory',
        'https://www.health.gov.za/wp-content/uploads/2025/12/BANNING-OF-TERBUFOS-advisory.pdf',
      ),
    ],
  ),
  _NewsArticle(
    category: 'Fact-check',
    date: '19 February 2025',
    title: 'Africa Check examines viral claims about more child deaths',
    summary:
        'Africa Check reviewed social-media claims of additional spaza-shop '
        'poisoning deaths and found them to be false. Verify urgent health '
        'claims before sharing them.',
    source: 'Africa Check',
    links: [
      _NewsLink(
        'Read the fact-check',
        'https://africacheck.org/fact-checks/meta-programme-fact-checks/social-media-reports-more-deaths-south-african-children',
      ),
    ],
  ),
  _NewsArticle(
    category: 'Analysis',
    date: '5 February 2025',
    title: 'Researchers assess South Africa’s response to food poisoning',
    summary:
        'Researchers argue that enforcement and registration alone cannot '
        'address the crisis. Their analysis also points to environmental '
        'health capacity and underlying local conditions.',
    source: 'Gauteng City-Region Observatory; The Conversation',
    links: [
      _NewsLink(
        'Read The Conversation',
        'https://theconversation.com/south-africas-food-poisoning-crisis-the-governments-response-isnt-dealing-with-the-real-issues-245951',
      ),
    ],
  ),
  _NewsArticle(
    category: 'Counterfeit goods',
    date: '20 January 2025',
    title: 'News24 reports counterfeit-condom concerns in spaza shops',
    summary:
        'This report covers a counterfeit-goods concern distinct from the '
        'food-borne illness investigations. Product authenticity and food '
        'safety are related consumer concerns, but they are not the same issue.',
    source: 'News24',
    links: [
      _NewsLink(
        'Read News24',
        'https://www.news24.com/life/wellness/counterfeit-crisis-how-south-africas-spaza-shops-shifted-from-food-frights-to-condom-conundrums-20250117',
      ),
    ],
  ),
  _NewsArticle(
    category: 'Official update',
    date: '15 November 2024',
    title: 'National address sets out the 2024 food-borne illness response',
    summary:
        'The address reported 890 food-borne illness incidents across '
        'provinces since September and at least 22 child deaths. It said tests '
        'linked six Naledi deaths to terbufos and found traces on a snack '
        'packet; later reporting noted that the precise exposure pathway '
        'remained unclear.',
    source: 'The Presidency; SABC News; Mail & Guardian',
    links: [
      _NewsLink(
        'Read the government address',
        'https://www.gov.za/news/speeches/president-cyril-ramaphosa-address-food-borne-illnesses-15-nov-2024',
      ),
      _NewsLink(
        'Watch SABC’s video report',
        'https://www.youtube.com/watch?v=NcNRwpd4s7A',
      ),
      _NewsLink(
        'Read the later update',
        'https://mg.co.za/the-green-guardian/2026-05-15-agriculture-minister-bans-toxic-pesticide-tied-to-soweto-child-deaths/',
      ),
    ],
  ),
  _NewsArticle(
    category: 'Early provincial tally',
    date: '11 November 2024',
    title: 'Gauteng reports an early tally of food-borne illness deaths',
    summary:
        'SAnews reported preliminary Gauteng figures of 23 deaths and at '
        'least 441 poisoning cases. These were an early provincial update, '
        'different in date and scope from later national figures.',
    source: 'SAnews',
    links: [
      _NewsLink(
        'Read SAnews',
        'https://www.sanews.gov.za/south-africa/food-borne-poisoning-claims-23-lives',
      ),
    ],
  ),
  _NewsArticle(
    category: 'South African video report',
    date: '6 November 2024',
    title: 'SABC reports on spaza-shop compliance inspections',
    summary:
        'This report covers authorities inspecting shops and checking '
        'compliance during the 2024 food-poisoning response.',
    source: 'SABC News',
    links: [
      _NewsLink(
        'Watch the SABC report',
        'https://www.youtube.com/watch?v=tMaCr8PnQjc',
      ),
    ],
  ),
  _NewsArticle(
    category: 'News report & video',
    date: '21 October 2024',
    title: 'SABC reports on the early investigation and health response',
    summary:
        'Health authorities were investigating suspected cases and had '
        'deployed environmental-health practitioners. The report includes '
        'an interview with the Health Minister.',
    source: 'SABC News',
    links: [
      _NewsLink(
        'Read the SABC report',
        'https://www.sabcnews.com/sabcnews/authorities-investigating-spaza-shop-food-poisoning-cases/',
      ),
      _NewsLink(
        'Watch the embedded interview',
        'https://www.youtube.com/watch?v=dZ-Ip6G4FSI',
      ),
    ],
  ),
];
