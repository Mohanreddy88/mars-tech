import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../../core/network/api_client.dart';
import 'school_repository.dart';

/// GET /api/school/dashboard — the school admin's dashboard (same figures as the web Dashboard).
class SchoolDashboard {
  SchoolDashboard(this._j);
  final Map<String, dynamic> _j;

  Map<String, dynamic> _m(String k) => (_j[k] as Map?)?.cast<String, dynamic>() ?? const {};
  static List<Map<String, dynamic>> _list(Object? v) =>
      (v as List?)?.map((e) => (e as Map).cast<String, dynamic>()).toList() ?? const [];
  static num _n(Map<String, dynamic> m, String k) => (m[k] as num?) ?? 0;

  // Today
  int get studentsTotal => _n(_m('students'), 'total').toInt();
  int get studentsPresent => _n(_m('students'), 'present').toInt();
  int get studentsAbsent => _n(_m('students'), 'absent').toInt();
  int get studentsNewThisMonth => _n(_m('students'), 'newThisMonth').toInt();
  int get staffTotal => _n(_m('staff'), 'total').toInt();
  int get staffPresent => _n(_m('staff'), 'present').toInt();
  int get staffOnLeave => _n(_m('staff'), 'onLeave').toInt();

  /// India: the current academic year ("2026-27"), null elsewhere.
  String? get academicYear => _j['academicYear'] as String?;
  int get classes => (_j['classes'] as num?)?.toInt() ?? 0;
  num get collectedToday => (_j['collectedToday'] as num?) ?? 0;
  int get receiptsToday => (_j['receiptsToday'] as num?)?.toInt() ?? 0;
  int get noticesThisMonth => (_j['noticesThisMonth'] as num?)?.toInt() ?? 0;

  // Fees
  num get billedThisMonth => _n(_m('fees'), 'billedThisMonth');
  num get collectedThisMonth => _n(_m('fees'), 'collectedThisMonth');
  num get overdue => _n(_m('fees'), 'overdue');
  int get overdueStudents => _n(_m('fees'), 'overdueStudents').toInt();
  List<Map<String, dynamic>> get feesByClass => _list(_m('fees')['byClass']);
  List<Map<String, dynamic>> get topOverdue => _list(_m('fees')['topOverdue']);

  // Attendance
  List<Map<String, dynamic>> get attendanceByClass => _list(_m('attendance')['byClass']);
  List<Map<String, dynamic>> get absentToday => _list(_m('attendance')['absentToday']);

  // Needs you
  int get pickupPeople => _n(_m('needs'), 'pickupPeople').toInt();
  int get absenceNotesUnseen => _n(_m('needs'), 'absenceNotesUnseen').toInt();

  /// India only: null elsewhere; `hasMarks` false until marks are entered.
  Map<String, dynamic>? get exams => (_j['exams'] as Map?)?.cast<String, dynamic>();
  List<Map<String, dynamic>> get examTop => _list(exams?['top']);
  List<Map<String, dynamic>> get examWeakSubjects => _list(exams?['weakSubjects']);

  /// School groups, head office on "All branches": each branch side by side (empty otherwise).
  List<Map<String, dynamic>> get branchRows => _list((_j['branches'] as Map?)?['rows']);
  String? get branchExamName => (_j['branches'] as Map?)?['examName'] as String?;

  List<Map<String, dynamic>> get birthdays => _list(_j['birthdays']);
  List<Map<String, dynamic>> get holidays => _list(_j['holidays']);
}

/// The school dashboard for admins of a company with school features on (null otherwise or on error).
final schoolDashboardProvider = FutureProvider.autoDispose<SchoolDashboard?>((ref) async {
  final me = await ref.watch(schoolMeProvider.future);
  if (!me.enabled || !me.isAdmin) return null;
  try {
    final r = await ref.watch(dioProvider).get<Map<String, dynamic>>('school/dashboard');
    return r.data == null ? null : SchoolDashboard(r.data!);
  } catch (_) {
    return null;
  }
});
