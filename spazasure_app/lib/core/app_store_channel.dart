/// Which Android store this build is for, chosen at build time:
///
///   flutter build appbundle --release                        -> Google Play (default)
///   flutter build apk --release --dart-define=STORE=huawei   -> Huawei AppGallery
///
/// A Huawei build skips Google Play's in-app update and sends people to AppGallery
/// instead of the Play Store for updates and ratings.
const String storeChannel = String.fromEnvironment(
  'STORE',
  defaultValue: 'play',
);

const bool isHuaweiBuild = storeChannel == 'huawei';

const String playStoreUrl =
    'https://play.google.com/store/apps/details?id=com.spazasure.spazasure_app';

/// Opens SpazaSure's page in the AppGallery app by package name, so it needs no
/// AppGallery app ID.
const String appGalleryUrl =
    'appmarket://details?id=com.spazasure.spazasure_app';

/// The store page for this Android build.
const String androidStoreUrl = isHuaweiBuild ? appGalleryUrl : playStoreUrl;
