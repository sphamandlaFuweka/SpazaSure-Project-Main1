import 'package:flutter/material.dart';

/// One answer to "What do you do?".
class Occupation {
  final String value;
  final String label;
  final IconData icon;
  const Occupation(this.value, this.label, this.icon);
}

/// The choices shoppers make at registration and in their profile, in one place.
class ShopperOptions {
  static const occupations = [
    Occupation('student', 'Student', Icons.school_rounded),
    Occupation('employed', 'Working', Icons.work_rounded),
    Occupation('self_employed', 'Self-employed', Icons.storefront_rounded),
    Occupation('unemployed', 'Not working', Icons.person_search_rounded),
    Occupation('pensioner', 'Pensioner', Icons.elderly_rounded),
    Occupation('other', 'Other', Icons.more_horiz_rounded),
  ];

  static String occupationLabel(String? value) => occupations
      .firstWhere(
        (o) => o.value == value,
        orElse: () => const Occupation('', '—', Icons.help_outline),
      )
      .label;

  static const languages = [
    'English',
    'isiZulu',
    'isiXhosa',
    'Sesotho',
    'Setswana',
    'Sepedi',
    'Xitsonga',
    'Tshivenda',
    'siSwati',
    'isiNdebele',
    'Afrikaans',
    'Other',
  ];

  static const provinces = [
    'KwaZulu-Natal',
    'Gauteng',
    'Eastern Cape',
    'Western Cape',
    'Limpopo',
    'Mpumalanga',
    'Free State',
    'North West',
    'Northern Cape',
  ];

  static const interests = [
    'Scan products and check product information',
    'Check product safety alerts',
    'Report suspicious products',
    'Find nearby spaza shops',
    'Discover promotions and bulk-buy deals',
    'Access cashback and rewards',
    'Compare products and prices',
  ];

  static const notifications = [
    'Important product safety notifications',
    'Scan and report updates',
    'Cashback and reward updates',
    'Deals and promotions',
  ];

  static const allergies = [
    'Peanuts',
    'Tree nuts',
    'Dairy',
    'Eggs',
    'Gluten/Wheat',
    'Soy',
    'Fish',
    'Shellfish',
    'Sesame',
  ];
}
