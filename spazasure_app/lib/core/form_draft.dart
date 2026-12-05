import 'dart:async';
import 'dart:convert';

import 'package:shared_preferences/shared_preferences.dart';

/// What someone has typed into a long form, kept on the phone so leaving the screen (or the
/// app closing) doesn't lose it. Saved a moment after each change; cleared once sent.
class FormDraft {
  final String key;
  final Duration expiresAfter;
  Timer? _debounce;

  FormDraft(String name, {this.expiresAfter = const Duration(days: 7)})
    : key = 'draft_$name';

  /// The saved fields, or null when there is no draft (or it is older than [expiresAfter]).
  Future<Map<String, dynamic>?> load() async {
    try {
      final prefs = await SharedPreferences.getInstance();
      final raw = prefs.getString(key);
      if (raw == null) return null;
      final saved = jsonDecode(raw) as Map<String, dynamic>;
      final at = DateTime.tryParse(saved['savedAt']?.toString() ?? '');
      if (at == null || DateTime.now().difference(at) > expiresAfter) {
        await prefs.remove(key);
        return null;
      }
      final fields = Map<String, dynamic>.from(saved['fields'] as Map);
      // A draft of empty fields isn't worth offering back
      final hasContent = fields.values.any(
        (v) => v != null && v.toString().trim().isNotEmpty,
      );
      return hasContent ? fields : null;
    } catch (_) {
      return null;
    }
  }

  /// Saves shortly after the last change, so typing doesn't write on every key.
  void save(Map<String, dynamic> fields) {
    _debounce?.cancel();
    _debounce = Timer(const Duration(milliseconds: 600), () => saveNow(fields));
  }

  Future<void> saveNow(Map<String, dynamic> fields) async {
    _debounce?.cancel();
    try {
      final prefs = await SharedPreferences.getInstance();
      await prefs.setString(
        key,
        jsonEncode({
          'savedAt': DateTime.now().toIso8601String(),
          'fields': fields,
        }),
      );
    } catch (_) {
      // A convenience only
    }
  }

  Future<void> clear() async {
    _debounce?.cancel();
    try {
      (await SharedPreferences.getInstance()).remove(key);
    } catch (_) {}
  }

  void dispose() => _debounce?.cancel();
}
