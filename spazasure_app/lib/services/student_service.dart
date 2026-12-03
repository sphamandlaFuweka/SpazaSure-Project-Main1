import 'api_service.dart';

/// A residence SpazaSure delivers to, and when its next delivery is.
class StudentResidence {
  final String id;
  final String name;
  final String campus;
  final String address;
  final String deliveryDayName;
  final DateTime? nextDeliveryDate;

  /// When to order by for the next delivery, e.g. "Thursday 18:00".
  final String orderBy;

  const StudentResidence({
    required this.id,
    required this.name,
    required this.campus,
    required this.address,
    required this.deliveryDayName,
    required this.nextDeliveryDate,
    required this.orderBy,
  });

  factory StudentResidence.fromJson(Map<String, dynamic> j) => StudentResidence(
    id: j['id']?.toString() ?? '',
    name: j['name']?.toString() ?? '',
    campus: j['campus']?.toString() ?? '',
    address: j['address']?.toString() ?? '',
    deliveryDayName: j['deliveryDayName']?.toString() ?? '',
    nextDeliveryDate: DateTime.tryParse(
      j['nextDeliveryDate']?.toString() ?? '',
    ),
    orderBy: j['orderBy']?.toString() ?? '',
  );

  static const _months = [
    'Jan',
    'Feb',
    'Mar',
    'Apr',
    'May',
    'Jun',
    'Jul',
    'Aug',
    'Sep',
    'Oct',
    'Nov',
    'Dec',
  ];

  /// "Friday 5 Dec"
  String get nextDeliveryText {
    final d = nextDeliveryDate;
    if (d == null) return deliveryDayName;
    return '$deliveryDayName ${d.day} ${_months[d.month - 1]}';
  }
}

/// The shopper's student account.
class StudentInfo {
  /// pending, approved or rejected
  final String status;
  final String campus;
  final String studentNumber;
  final String? room;
  final StudentResidence? residence;
  final bool hasCard;

  /// none, checking, passed, warning, failed, unavailable
  final String checkStatus;
  final String? checkSummary;
  final String? reviewNote;

  const StudentInfo({
    required this.status,
    required this.campus,
    required this.studentNumber,
    this.room,
    this.residence,
    required this.hasCard,
    required this.checkStatus,
    this.checkSummary,
    this.reviewNote,
  });

  bool get approved => status == 'approved';
  bool get rejected => status == 'rejected';
  bool get checking => checkStatus == 'checking';

  factory StudentInfo.fromJson(Map<String, dynamic> j) => StudentInfo(
    status: j['status']?.toString() ?? 'pending',
    campus: j['campus']?.toString() ?? '',
    studentNumber: j['studentNumber']?.toString() ?? '',
    room: j['room']?.toString(),
    residence: j['residence'] is Map<String, dynamic>
        ? StudentResidence.fromJson(j['residence'] as Map<String, dynamic>)
        : null,
    hasCard: j['hasCard'] == true,
    checkStatus: j['checkStatus']?.toString() ?? 'none',
    checkSummary: j['checkSummary']?.toString(),
    reviewNote: j['reviewNote']?.toString(),
  );
}

class StudentOverview {
  final StudentInfo? student;
  final List<String> campuses;
  final double minOrderAmount;

  const StudentOverview({
    this.student,
    required this.campuses,
    required this.minOrderAmount,
  });
}

class StudentService {
  static Future<StudentOverview> get() async {
    final res = await ApiService.get('/customer/student');
    final data = (res['data'] as Map?)?.cast<String, dynamic>() ?? const {};
    return StudentOverview(
      student: data['student'] is Map<String, dynamic>
          ? StudentInfo.fromJson(data['student'] as Map<String, dynamic>)
          : null,
      campuses: (data['campuses'] as List? ?? const [])
          .map((c) => c.toString())
          .toList(),
      minOrderAmount: (data['minOrderAmount'] as num?)?.toDouble() ?? 150,
    );
  }

  static Future<List<StudentResidence>> residences(String campus) async {
    final res = await ApiService.get(
      '/customer/student/residences?campus=${Uri.encodeQueryComponent(campus)}',
    );
    return (res['data'] as List? ?? const [])
        .whereType<Map<String, dynamic>>()
        .map(StudentResidence.fromJson)
        .toList();
  }

  static Future<StudentInfo> save({
    required String campus,
    required String studentNumber,
    String? residenceId,
    String? room,
  }) async {
    final res = await ApiService.put('/customer/student', {
      'campus': campus,
      'studentNumber': studentNumber,
      'residenceId': residenceId,
      'room': room,
    });
    return StudentInfo.fromJson(res['data'] as Map<String, dynamic>);
  }

  static Future<void> uploadCard(List<int> bytes, String fileName) =>
      ApiService.uploadFile(
        '/customer/student/card',
        fieldName: 'file',
        fileBytes: bytes,
        fileName: fileName,
      );
}
