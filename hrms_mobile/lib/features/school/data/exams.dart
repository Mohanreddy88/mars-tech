import 'dart:typed_data';

import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../../core/network/api_client.dart';

// India exams (HrmsApi ExamsController, /api/school/exams): marks entry and results for admins and
// class teachers (their own classes), progress cards, hall tickets and the date sheet as PDFs.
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
  const ExamClass({required this.id, required this.name, required this.children});
  final int id;
  final String name;
  final int children;
  factory ExamClass.fromJson(Map<String, dynamic> j) =>
      ExamClass(id: _i(j['id']), name: j['name'] as String? ?? '', children: _i(j['children']));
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
  const MyExams({this.yearName, required this.isAdmin, required this.classes, required this.exams, required this.subjects});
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
      isLocked: e['isLocked'] == true,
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
        isLocked: (j['exam'] as Map?)?['isLocked'] == true,
        rows: _list(j['students'], AttendanceRow.fromJson),
      );
}

class SubjectResult {
  const SubjectResult({required this.subjectId, required this.subject, this.marks, required this.absent, this.grade,
      this.failed = false, this.countsInTotal = true});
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
        absent: j['absent'] == true,
        grade: _s(j['grade']),
        failed: j['failed'] == true,
        countsInTotal: j['countsInTotal'] != false,
      );
}

class StudentResult {
  const StudentResult({required this.studentId, required this.fullName, this.rollNo, required this.subjects,
      required this.total, required this.maxTotal, this.percent, this.grade, this.gpa, required this.complete,
      this.rank, this.remark, this.gender, this.photoUpdatedAt});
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
  const ExamResults({required this.examName, required this.isLocked, required this.results, required this.grades});
  final String examName;
  final bool isLocked;
  final List<StudentResult> results;
  /// Highest grade first.
  final List<GradeBand> grades;

  factory ExamResults.fromJson(Map<String, dynamic> j) {
    final e = (j['exam'] as Map?)?.cast<String, dynamic>() ?? const {};
    final grades = _list(j['grades'], GradeBand.fromJson)..sort((a, b) => b.minPercent.compareTo(a.minPercent));
    return ExamResults(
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
