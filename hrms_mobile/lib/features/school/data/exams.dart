import 'dart:typed_data';

import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../../core/network/api_client.dart';

// India exams (HrmsApi ExamsController, /api/school/exams): marks entry and results for admins and
// class teachers (their own classes; subject teachers only their own subjects), co-curricular grades, progress cards, hall tickets and the date sheet as PDFs.
// Setting up subjects, exams, the date sheet and the grade scale stays on the website.

int _i(Object? v) => (v as num?)?.toInt() ?? 0;
int? _iN(Object? v) => (v as num?)?.toInt();
double? _d(Object? v) => (v as num?)?.toDouble();
String? _s(Object? v) => v is String && v.isNotEmpty ? v : null;
List<T> _list<T>(Object? v, T Function(Map<String, dynamic>) f) =>
    v is List ? v.whereType<Map<String, dynamic>>().map(f).toList() : <T>[];

/// "35", "35.5"
String marksText(double? v) => v == null ? '' : (v == v.roundToDouble() ? v.toStringAsFixed(0) : '$v');

class ExamClass {
  const ExamClass({required this.id, required this.name, required this.children, this.full = true, this.areas = false});
  final int id;
  final String name;
  final int children;
  /// Every subject, attendance, results and cards; false = a subject teacher (own subjects only).
  final bool full;
  /// May give co-curricular grades (Art, Sports, Behaviour …).
  final bool areas;
  factory ExamClass.fromJson(Map<String, dynamic> j) =>
      ExamClass(id: _i(j['id']), name: j['name'] as String? ?? '', children: _i(j['children']),
          full: j['full'] != false, areas: j['areas'] == true);
}

class ExamInfo {
  const ExamInfo({required this.id, required this.name, required this.maxMarks, required this.isLocked,
      required this.classIds, this.startDate, this.endDate, required this.papers});
  final int id;
  final String name;
  final double maxMarks;
  final bool isLocked;
  final List<int> classIds;
  final DateTime? startDate;
  final DateTime? endDate;
  /// Papers on the date sheet (all classes); 0 = no date sheet yet.
  final int papers;

  factory ExamInfo.fromJson(Map<String, dynamic> j) => ExamInfo(
        id: _i(j['id']),
        name: j['name'] as String? ?? '',
        maxMarks: _d(j['maxMarks']) ?? 0,
        isLocked: j['isLocked'] == true,
        classIds: (j['classIds'] as List?)?.map((e) => (e as num).toInt()).toList() ?? const [],
        startDate: DateTime.tryParse(j['startDate'] as String? ?? ''),
        endDate: DateTime.tryParse(j['endDate'] as String? ?? ''),
        papers: _i(j['papers']),
      );
}

class ClassSubject {
  const ClassSubject({required this.classId, required this.subjectId, required this.name, this.code});
  final int classId;
  final int subjectId;
  final String name;
  final String? code;
  factory ClassSubject.fromJson(Map<String, dynamic> j) => ClassSubject(
      classId: _i(j['classId']), subjectId: _i(j['subjectId']), name: j['name'] as String? ?? '', code: _s(j['code']));
}

/// GET exams/mine: what this login may enter marks for (current academic year).
class MyExams {
  const MyExams({this.yearName, required this.isAdmin, required this.classes, required this.exams, required this.subjects,
      this.unmatched = const []});
  /// Timetable subjects of a subject teacher that no exam subject is called, e.g. "Karate (V-A)".
  final List<String> unmatched;
  final String? yearName;
  final bool isAdmin;
  final List<ExamClass> classes;
  final List<ExamInfo> exams;
  final List<ClassSubject> subjects;

  List<ExamInfo> examsOf(int classId) => exams.where((e) => e.classIds.contains(classId)).toList();
  List<ClassSubject> subjectsOf(int classId) => subjects.where((s) => s.classId == classId).toList();

  factory MyExams.fromJson(Map<String, dynamic> j) => MyExams(
        yearName: _s((j['currentYear'] as Map?)?['name']),
        isAdmin: j['isAdmin'] == true,
        classes: _list(j['classes'], ExamClass.fromJson),
        exams: _list(j['exams'], ExamInfo.fromJson),
        subjects: _list(j['subjects'], ClassSubject.fromJson),
        unmatched: (j['unmatched'] as List?)?.whereType<String>().toList() ?? const [],
      );
}

/// One child's marks in a subject, edited on the phone.
class MarkRow {
  MarkRow({required this.studentId, required this.name, this.admissionNo, this.roll, this.marks, this.absent = false,
      this.gender, this.photoUpdatedAt})
      : savedMarks = marks,
        savedAbsent = absent;
  final int studentId;
  final String name;
  /// "Boy" / "Girl" and the photo's version (null = no photo): the picture beside the name.
  final String? gender;
  final String? photoUpdatedAt;
  final String? admissionNo;
  final int? roll;
  double? marks;
  bool absent;
  double? savedMarks;
  bool savedAbsent;

  bool get changed => marks != savedMarks || absent != savedAbsent;
  bool get entered => absent || marks != null;

  factory MarkRow.fromJson(Map<String, dynamic> j) => MarkRow(
        studentId: _i(j['id']),
        name: j['name'] as String? ?? '',
        admissionNo: _s(j['admissionNo']),
        roll: _iN(j['roll']),
        marks: _d(j['marks']),
        absent: j['absent'] == true,
        gender: _s(j['gender']),
        photoUpdatedAt: _s(j['photoUpdatedAt']),
      );
}

class MarkSheet {
  const MarkSheet({required this.examName, required this.maxMarks, required this.isLocked, required this.rows});
  final String examName;
  final double maxMarks;
  final bool isLocked;
  final List<MarkRow> rows;

  factory MarkSheet.fromJson(Map<String, dynamic> j) {
    final e = (j['exam'] as Map?)?.cast<String, dynamic>() ?? const {};
    return MarkSheet(
      examName: e['name'] as String? ?? '',
      maxMarks: _d(e['maxMarks']) ?? 0,
      // Marks published to parents are closed too
      isLocked: e['isLocked'] == true || e['isPublished'] == true,
      rows: _list(j['students'], MarkRow.fromJson),
    );
  }
}

/// One child's attendance for the exam's progress card: days present of the working days, edited on the phone.
class AttendanceRow {
  AttendanceRow({required this.studentId, required this.name, this.admissionNo, this.roll, this.gender, this.photoUpdatedAt,
      this.present, this.working, this.registerPresent = 0, this.registerWorking = 0})
      : savedPresent = present,
        savedWorking = working;
  /// Most working days the server accepts.
  static const maxDays = 366;

  final int studentId;
  final String name;
  final String? admissionNo;
  final int? roll;
  final String? gender;
  final String? photoUpdatedAt;
  int? present;
  int? working;
  int? savedPresent;
  int? savedWorking;
  /// Counted from the daily register: printed on the card while nothing is typed.
  final int registerPresent;
  final int registerWorking;

  bool get entered => present != null && working != null;

  /// Only the working days are filled ("Fill for all") and nothing was saved before: not saved yet.
  bool get waitingForPresent => present == null && working != null && savedPresent == null && savedWorking == null;
  bool get changed => (present != savedPresent || working != savedWorking) && !waitingForPresent;

  /// What is wrong with the boxes, or null.
  String? get problem {
    final p = present, w = working;
    if (w != null && (w < 1 || w > maxDays)) return 'Working days: 1 to $maxDays';
    if (p != null && w != null && p > w) return "Present can't be more than working days";
    if (changed && (p == null) != (w == null)) return 'Enter both boxes, or leave both empty';
    return null;
  }

  factory AttendanceRow.fromJson(Map<String, dynamic> j) => AttendanceRow(
        studentId: _i(j['id']),
        name: j['name'] as String? ?? '',
        admissionNo: _s(j['admissionNo']),
        roll: _iN(j['roll']),
        gender: _s(j['gender']),
        photoUpdatedAt: _s(j['photoUpdatedAt']),
        present: _iN(j['presentDays']),
        working: _iN(j['workingDays']),
        registerPresent: _i(j['registerPresentDays']),
        registerWorking: _i(j['registerWorkingDays']),
      );
}

class AttendanceSheet {
  const AttendanceSheet({required this.isLocked, required this.rows});
  final bool isLocked;
  final List<AttendanceRow> rows;

  /// From the whole-class marks sheet (GET exams/{id}/marks/grid).
  factory AttendanceSheet.fromJson(Map<String, dynamic> j) => AttendanceSheet(
        isLocked: (j['exam'] as Map?)?['isLocked'] == true || (j['exam'] as Map?)?['isPublished'] == true,
        rows: _list(j['students'], AttendanceRow.fromJson),
      );
}

/// One child's co-curricular grades (area id → letter), chosen on the phone.
class AreaRow {
  AreaRow({required this.studentId, required this.name, this.admissionNo, this.roll, this.gender, this.photoUpdatedAt,
      required this.grades})
      : saved = Map.of(grades);
  final int studentId;
  final String name;
  final String? admissionNo;
  final int? roll;
  final String? gender;
  final String? photoUpdatedAt;
  final Map<int, String> grades;
  Map<int, String> saved;

  /// Areas whose grade differs from what was saved.
  Iterable<int> get changed => {...grades.keys, ...saved.keys}.where((a) => grades[a] != saved[a]);

  factory AreaRow.fromJson(Map<String, dynamic> j) => AreaRow(
        studentId: _i(j['id']),
        name: j['name'] as String? ?? '',
        admissionNo: _s(j['admissionNo']),
        roll: _iN(j['roll']),
        gender: _s(j['gender']),
        photoUpdatedAt: _s(j['photoUpdatedAt']),
        grades: {
          for (final g in (j['grades'] as List? ?? const []).whereType<Map>()) _i(g['areaId']): g['grade'] as String? ?? '',
        },
      );
}

class AreaSheet {
  const AreaSheet({required this.isLocked, required this.scale, required this.areas, required this.rows});
  final bool isLocked;
  /// The school's letters, best first.
  final List<String> scale;
  final List<({int id, String name})> areas;
  final List<AreaRow> rows;

  factory AreaSheet.fromJson(Map<String, dynamic> j) => AreaSheet(
        isLocked: (j['exam'] as Map?)?['isLocked'] == true || (j['exam'] as Map?)?['isPublished'] == true,
        scale: (j['scale'] as List?)?.whereType<String>().toList() ?? const [],
        areas: _list(j['areas'], (a) => (id: _i(a['id']), name: a['name'] as String? ?? '')),
        rows: _list(j['students'], AreaRow.fromJson),
      );
}

class SubjectResult {
  const SubjectResult({required this.subjectId, required this.subject, this.marks, required this.absent, this.grade,
      this.failed = false, this.countsInTotal = true, this.maxMarks = 0});
  final double maxMarks;
  final int subjectId;
  final String subject;
  final double? marks;
  final bool absent;
  final String? grade;
  /// Below the school's pass mark, or absent ("*").
  final bool failed;
  /// False = "#": shown but not added to the total / GPA.
  final bool countsInTotal;
  factory SubjectResult.fromJson(Map<String, dynamic> j) => SubjectResult(
        subjectId: _i(j['subjectId']),
        subject: j['subject'] as String? ?? '',
        marks: _d(j['marks']),
        maxMarks: _d(j['maxMarks']) ?? 0,
        absent: j['absent'] == true,
        grade: _s(j['grade']),
        failed: j['failed'] == true,
        countsInTotal: j['countsInTotal'] != false,
      );
}

class StudentResult {
  const StudentResult({required this.studentId, required this.fullName, this.rollNo, required this.subjects,
      required this.total, required this.maxTotal, this.percent, this.grade, this.gpa, required this.complete,
      this.rank, this.remark, this.gender, this.photoUpdatedAt, this.areas = const []});
  /// Co-curricular grades, not part of the total.
  final List<({String area, String grade})> areas;
  final int studentId;
  final String fullName;
  final String? gender;
  /// From the results' "photos" map (null = no photo).
  final String? photoUpdatedAt;
  final int? rollNo;
  final List<SubjectResult> subjects;
  final double total;
  final double maxTotal;
  final double? percent;
  final String? grade;
  final double? gpa;
  final bool complete;
  final int? rank;
  final String? remark;

  factory StudentResult.fromJson(Map<String, dynamic> j) => StudentResult(
        studentId: _i(j['studentId']),
        fullName: j['fullName'] as String? ?? '',
        rollNo: _iN(j['rollNo']),
        subjects: _list(j['subjects'], SubjectResult.fromJson),
        total: _d(j['total']) ?? 0,
        maxTotal: _d(j['maxTotal']) ?? 0,
        percent: _d(j['percent']),
        grade: _s(j['grade']),
        gpa: _d(j['gpa']),
        complete: j['complete'] == true,
        rank: _iN(j['rank']),
        remark: _s(j['remark']),
        areas: _list(j['areas'], (a) => (area: a['area'] as String? ?? '', grade: a['grade'] as String? ?? '')),
        gender: _s(j['gender']),
        photoUpdatedAt: _s(j['photoUpdatedAt']),
      );
}

class GradeBand {
  const GradeBand({required this.grade, required this.minPercent});
  final String grade;
  final double minPercent;
  factory GradeBand.fromJson(Map<String, dynamic> j) =>
      GradeBand(grade: j['grade'] as String? ?? '', minPercent: _d(j['minPercent']) ?? 0);
}

class ExamResults {
  const ExamResults({required this.examName, required this.isLocked, required this.results, required this.grades,
      this.canPublish = false, this.publishedAt, this.publishedBy});
  /// The office may publish / unpublish this class's results.
  final bool canPublish;
  /// Null = parents don't see them.
  final DateTime? publishedAt;
  final String? publishedBy;
  final String examName;
  final bool isLocked;
  final List<StudentResult> results;
  /// Highest grade first.
  final List<GradeBand> grades;

  factory ExamResults.fromJson(Map<String, dynamic> j) {
    final e = (j['exam'] as Map?)?.cast<String, dynamic>() ?? const {};
    final grades = _list(j['grades'], GradeBand.fromJson)..sort((a, b) => b.minPercent.compareTo(a.minPercent));
    final p = (j['publishing'] as Map?)?.cast<String, dynamic>() ?? const {};
    return ExamResults(
      canPublish: p['canPublish'] == true,
      publishedAt: _utc(p['publishedAt']),
      publishedBy: _s(p['publishedBy']),
      examName: e['name'] as String? ?? '',
      isLocked: e['isLocked'] == true,
      // Each result gets its photo version from the "photos" map (student id → version)
      results: _list(j['results'], (Map<String, dynamic> r) =>
          StudentResult.fromJson({...r, 'photoUpdatedAt': (j['photos'] as Map?)?['${r['studentId']}']})),
      grades: grades,
    );
  }

  String? gradeOf(double percent) {
    for (final g in grades) {
      if (percent >= g.minPercent) return g.grade;
    }
    return grades.isEmpty ? null : grades.last.grade;
  }
}

/// An API time (UTC, sent without a zone).
DateTime? _utc(dynamic v) {
  final d = v is String ? DateTime.tryParse(v) : null;
  return d == null || d.isUtc ? d : DateTime.utc(d.year, d.month, d.day, d.hour, d.minute, d.second);
}

/// A parent's view of one published exam (GET exams/my-results).
class ChildExamResult {
  const ChildExamResult({required this.id, required this.name, this.publishedAt, required this.state,
      this.feesDue, this.canPay = false, this.result});
  final int id;
  final String name;
  final DateTime? publishedAt;
  /// Ready, NotReady (marks missing) or FeesDue (held back until fees are paid; no marks are sent).
  final String state;
  final double? feesDue;
  /// The due fees are on the parent's Fees page.
  final bool canPay;
  final StudentResult? result;

  factory ChildExamResult.fromJson(Map<String, dynamic> j) => ChildExamResult(
        id: _i(j['id']),
        name: j['name'] as String? ?? '',
        publishedAt: _utc(j['publishedAt']),
        state: j['state'] as String? ?? 'NotReady',
        feesDue: _d(j['feesDue']),
        canPay: j['canPay'] == true,
        result: j['result'] == null ? null : StudentResult.fromJson((j['result'] as Map).cast<String, dynamic>()),
      );
}

class ExamsRepository {
  ExamsRepository(this._dio);
  final Dio _dio;
  static const _base = 'school/exams';

  Future<MyExams> mine() async {
    final r = await _dio.get<Map<String, dynamic>>('$_base/mine');
    return MyExams.fromJson(r.data ?? const {});
  }

  Future<MarkSheet> marks(int examId, int classId, int subjectId) async {
    final r = await _dio.get<Map<String, dynamic>>('$_base/$examId/marks',
        queryParameters: {'classId': classId, 'subjectId': subjectId});
    return MarkSheet.fromJson(r.data ?? const {});
  }

  Future<void> saveMarks(int examId, int classId, int subjectId, List<MarkRow> rows) => _dio.put<void>(
        '$_base/$examId/marks',
        data: {
          'classId': classId,
          'subjectId': subjectId,
          'rows': [
            for (final r in rows) {'studentId': r.studentId, 'marks': r.absent ? null : r.marks, 'absent': r.absent},
          ],
        },
      );

  Future<AttendanceSheet> attendance(int examId, int classId) async {
    final r = await _dio.get<Map<String, dynamic>>('$_base/$examId/marks/grid', queryParameters: {'classId': classId});
    return AttendanceSheet.fromJson(r.data ?? const {});
  }

  /// Saves only the attendance of these children (no marks are sent, so none change).
  Future<void> saveAttendance(int examId, int classId, List<AttendanceRow> rows) => _dio.put<void>(
        '$_base/$examId/marks/grid',
        data: {
          'classId': classId,
          'cells': const <Object>[],
          'attendance': [
            for (final r in rows) {'studentId': r.studentId, 'workingDays': r.working, 'presentDays': r.present},
          ],
        },
      );

  Future<AreaSheet> areaGrades(int examId, int classId) async {
    final r = await _dio.get<Map<String, dynamic>>('$_base/$examId/area-grades', queryParameters: {'classId': classId});
    return AreaSheet.fromJson(r.data ?? const {});
  }

  /// Saves only the grades that changed.
  Future<void> saveAreaGrades(int examId, int classId, List<AreaRow> rows) => _dio.put<void>(
        '$_base/$examId/area-grades',
        data: {
          'classId': classId,
          'cells': [
            for (final r in rows)
              for (final a in r.changed) {'studentId': r.studentId, 'areaId': a, 'grade': r.grades[a]},
          ],
        },
      );

  Future<ExamResults> results(int examId, int classId) async {
    final r = await _dio.get<Map<String, dynamic>>('$_base/$examId/results', queryParameters: {'classId': classId});
    return ExamResults.fromJson(r.data ?? const {});
  }

  Future<void> saveRemarks(int examId, int classId, Map<int, String> remarks) => _dio.put<void>(
        '$_base/$examId/remarks',
        data: {
          'classId': classId,
          'rows': [for (final e in remarks.entries) {'studentId': e.key, 'remark': e.value}],
        },
      );

  Future<void> publish(int examId, int classId, {required bool notify}) =>
      _dio.post<void>('$_base/$examId/publish', data: {'classId': classId, 'notify': notify});

  Future<void> unpublish(int examId, int classId) =>
      _dio.delete<void>('$_base/$examId/publish', queryParameters: {'classId': classId});

  /// A parent's own child: the results the school has published this year, newest first.
  Future<List<ChildExamResult>> myResults(int studentId) async {
    final r = await _dio.get<Map<String, dynamic>>('$_base/my-results', queryParameters: {'studentId': studentId});
    return _list(r.data?['exams'], ChildExamResult.fromJson);
  }

  Future<Uint8List> myCard(int examId, int studentId) => _pdf('$_base/$examId/my-card', {'studentId': studentId});

  Future<Uint8List> _pdf(String path, Map<String, dynamic> query) async {
    final r = await _dio.get<List<int>>(path,
        queryParameters: query,
        options: Options(responseType: ResponseType.bytes, receiveTimeout: const Duration(seconds: 90)));
    return Uint8List.fromList(r.data ?? const []);
  }

  Future<Uint8List> progressCards(int examId, int classId, {int? studentId}) =>
      _pdf('$_base/$examId/progress-cards', {'classId': classId, if (studentId != null) 'studentId': studentId});

  Future<Uint8List> annualCards(int classId, {int? studentId}) =>
      _pdf('$_base/annual-cards', {'classId': classId, if (studentId != null) 'studentId': studentId});

  Future<Uint8List> hallTickets(int examId, int classId, {int? studentId}) =>
      _pdf('$_base/$examId/hall-tickets', {'classId': classId, if (studentId != null) 'studentId': studentId});

  Future<Uint8List> dateSheet(int examId, int classId) => _pdf('$_base/$examId/date-sheet', {'classId': classId});
}

final examsRepositoryProvider = Provider<ExamsRepository>((ref) => ExamsRepository(ref.watch(dioProvider)));

final myExamsProvider = FutureProvider.autoDispose<MyExams>((ref) => ref.watch(examsRepositoryProvider).mine());

final childResultsProvider = FutureProvider.autoDispose.family<List<ChildExamResult>, int>(
    (ref, studentId) => ref.watch(examsRepositoryProvider).myResults(studentId));
