import 'dart:typed_data';

import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../../core/network/api_client.dart';
import 'school_repository.dart' show PickedFile;

int _i(dynamic v) => (v as num?)?.toInt() ?? 0;
String _s(dynamic v) => v as String? ?? '';
List<T> _list<T>(dynamic v, T Function(Map<String, dynamic>) f) =>
    [for (final x in v as List<dynamic>? ?? const []) f(x as Map<String, dynamic>)];

/// A photo or PDF attached to homework.
class HomeworkFile {
  const HomeworkFile({required this.id, required this.fileName, required this.contentType});
  final int id;
  final String fileName;
  final String contentType;
  bool get isPdf => contentType == 'application/pdf';

  factory HomeworkFile.fromJson(Map<String, dynamic> j) =>
      HomeworkFile(id: _i(j['id']), fileName: _s(j['fileName']), contentType: _s(j['contentType']));
}

/// One subject's homework for one class. [by] is the teacher; [done] is the parent's own tick.
class HomeworkItem {
  const HomeworkItem({required this.id, required this.classId, required this.date, required this.subject, required this.text,
      required this.dueDate, required this.by, this.told = false, this.canEdit = false, this.done = false, this.files = const []});
  final int id;
  final int classId;
  final String date;
  final String subject;
  final String text;
  final String dueDate;
  final String by;
  final bool told;
  final bool canEdit;
  final bool done;
  final List<HomeworkFile> files;

  factory HomeworkItem.fromJson(Map<String, dynamic> j) => HomeworkItem(
        id: _i(j['id']),
        classId: _i(j['classId']),
        date: _s(j['date']),
        subject: _s(j['subject']),
        text: _s(j['text']),
        dueDate: _s(j['dueDate']),
        by: _s(j['createdByName'] ?? j['teacher']),
        told: j['told'] == true,
        canEdit: j['canEdit'] == true,
        done: j['done'] == true,
        files: _list(j['files'], HomeworkFile.fromJson),
      );
}

class HomeworkClass {
  const HomeworkClass({required this.id, required this.name, required this.anySubject, required this.subjects, required this.rows});
  final int id;
  final String name;

  /// False: the teacher only takes [subjects] in this class and may give homework for those only.
  final bool anySubject;
  final List<String> subjects;
  final List<HomeworkItem> rows;

  factory HomeworkClass.fromJson(Map<String, dynamic> j) => HomeworkClass(
        id: _i(j['id']),
        name: _s(j['name']),
        anySubject: j['anySubject'] == true,
        subjects: [for (final s in j['subjects'] as List<dynamic>? ?? const []) s as String],
        rows: _list(j['rows'], HomeworkItem.fromJson),
      );
}

/// One day's homework of the classes this login may see.
class HomeworkDay {
  const HomeworkDay({required this.date, required this.today, required this.nextSchoolDay, required this.maxDate,
      required this.isSchoolDay, required this.noticeAt, required this.classes});
  final String date;
  final String today;
  final String nextSchoolDay;
  final String maxDate;
  final bool isSchoolDay;
  final String noticeAt;
  final List<HomeworkClass> classes;

  bool get canAdd => date.compareTo(today) >= 0 && date.compareTo(maxDate) <= 0;

  /// Classes this login looks after with nothing on a school day.
  List<HomeworkClass> get without => isSchoolDay ? [for (final c in classes) if (c.anySubject && c.rows.isEmpty) c] : const [];

  factory HomeworkDay.fromJson(Map<String, dynamic> j) => HomeworkDay(
        date: _s(j['date']),
        today: _s(j['today']),
        nextSchoolDay: _s(j['nextSchoolDay']),
        maxDate: _s(j['maxDate']),
        isSchoolDay: j['isSchoolDay'] == true,
        noticeAt: _s(j['noticeAt']),
        classes: _list(j['classes'], HomeworkClass.fromJson),
      );
}

/// Subjects that may be given to every chosen class: a subject teacher's own ones, else suggestions from any of them.
List<String> homeworkSubjects(Iterable<HomeworkClass> chosen) {
  final own = [for (final c in chosen) if (!c.anySubject) c];
  final all = own.isNotEmpty ? own.first.subjects : [for (final c in chosen) ...c.subjects];
  final seen = <String>{};
  return [
    for (final s in all)
      if (own.every((c) => c.subjects.any((x) => x.toLowerCase() == s.toLowerCase())) && seen.add(s.toLowerCase())) s,
  ];
}

class ChildHomework {
  const ChildHomework({required this.today, required this.dueSoon, required this.earlier});
  final String today;
  final List<HomeworkItem> dueSoon;
  final List<HomeworkItem> earlier;

  factory ChildHomework.fromJson(Map<String, dynamic> j) => ChildHomework(
        today: _s(j['today']),
        dueSoon: _list(j['dueSoon'], HomeworkItem.fromJson),
        earlier: _list(j['earlier'], HomeworkItem.fromJson),
      );
}

/// Errors come out as Dio errors; screens show them with ApiException.from.
class HomeworkRepository {
  HomeworkRepository(this._dio);
  final Dio _dio;
  static const _base = 'school/homework';

  Future<HomeworkDay> day(String? date) async {
    final r = await _dio.get<Map<String, dynamic>>(_base, queryParameters: {if (date != null) 'date': date});
    return HomeworkDay.fromJson(r.data ?? const {});
  }

  Future<List<int>> create({required List<int> classIds, required String date, required String subject, required String text,
      required String dueDate}) async {
    final r = await _dio.post<Map<String, dynamic>>(_base,
        data: {'classIds': classIds, 'date': date, 'subject': subject, 'text': text, 'dueDate': dueDate});
    return [for (final x in r.data?['ids'] as List<dynamic>? ?? const []) _i(x)];
  }

  Future<void> update(int id, {required String subject, required String text, required String dueDate}) =>
      _dio.put<dynamic>('$_base/$id', data: {'subject': subject, 'text': text, 'dueDate': dueDate});

  Future<void> remove(int id) => _dio.delete<dynamic>('$_base/$id');

  /// One photo for the homework just given (every class gets it).
  Future<void> addPhoto(List<int> ids, PickedFile file) => _dio.post<dynamic>('$_base/files?${ids.map((i) => 'ids=$i').join('&')}',
      data: FormData.fromMap({'file': MultipartFile.fromBytes(file.bytes, filename: file.name)}),
      options: Options(sendTimeout: const Duration(minutes: 5), receiveTimeout: const Duration(minutes: 2)));

  Future<void> removeFile(int id) => _dio.delete<dynamic>('$_base/files/$id');

  Future<Uint8List> file(int id) async {
    final r = await _dio.get<List<int>>('$_base/files/$id',
        options: Options(responseType: ResponseType.bytes, receiveTimeout: const Duration(minutes: 5)));
    return Uint8List.fromList(r.data ?? const []);
  }

  Future<ChildHomework> child(int studentId) async {
    final r = await _dio.get<Map<String, dynamic>>('$_base/child/$studentId');
    return ChildHomework.fromJson(r.data ?? const {});
  }

  Future<void> setDone(int id, int studentId, bool done) =>
      _dio.put<dynamic>('$_base/$id/done', data: {'studentId': studentId, 'done': done});

  Future<({bool enabled, String noticeAt})> settings() async => _settings(await _dio.get<Map<String, dynamic>>('$_base/settings'));

  Future<({bool enabled, String noticeAt})> saveSettings(bool enabled, String noticeAt) async =>
      _settings(await _dio.put<Map<String, dynamic>>('$_base/settings', data: {'enabled': enabled, 'noticeAt': noticeAt}));

  ({bool enabled, String noticeAt}) _settings(Response<Map<String, dynamic>> r) =>
      (enabled: r.data?['enabled'] == true, noticeAt: _s(r.data?['noticeAt']));
}

final homeworkRepositoryProvider = Provider<HomeworkRepository>((ref) => HomeworkRepository(ref.watch(dioProvider)));

/// One day (null = today).
final homeworkDayProvider = FutureProvider.autoDispose.family<HomeworkDay, String?>(
    (ref, date) => ref.watch(homeworkRepositoryProvider).day(date));

final childHomeworkProvider = FutureProvider.autoDispose.family<ChildHomework, int>(
    (ref, studentId) => ref.watch(homeworkRepositoryProvider).child(studentId));
