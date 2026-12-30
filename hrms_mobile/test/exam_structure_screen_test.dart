import 'package:dio/dio.dart';
import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:hrms_mobile/features/school/data/exams.dart';
import 'package:hrms_mobile/features/school/presentation/exams_screen.dart';

class _FakeExams extends ExamsRepository {
  _FakeExams({this.full = true, this.subjects = true}) : super(Dio());
  final bool full;
  final bool subjects;
  Map<int, Map<int, String?>>? saved;

  @override
  Future<MyExams> mine() async => MyExams.fromJson({
        'currentYear': {'name': '2026-27'},
        'isAdmin': false,
        'classes': [{'id': 5, 'name': '6th-A', 'children': 2, 'full': full, 'areas': true}],
        'exams': [{'id': 9, 'name': 'FA-1', 'maxMarks': 50, 'isLocked': false, 'classIds': [5], 'papers': 0}],
        'subjects': [if (subjects) {'classId': 5, 'subjectId': 1, 'name': 'Telugu'}],
        'unmatched': [if (!full) 'Karate (6th-A)'],
      });

  @override
  Future<MarkSheet> marks(int examId, int classId, int subjectId) async => MarkSheet.fromJson({
        'exam': {'id': 9, 'name': 'FA-1', 'maxMarks': 50},
        'students': [{'id': 1, 'name': 'Asha', 'roll': 1}],
      });

  @override
  Future<AreaSheet> areaGrades(int examId, int classId) async => AreaSheet.fromJson({
        'exam': {'id': 9, 'isLocked': false, 'isPublished': false},
        'scale': ['A+', 'A', 'B', 'C', 'D'],
        'areas': [{'id': 1, 'name': 'Art'}, {'id': 2, 'name': 'Sports'}],
        'students': [
          {'id': 1, 'name': 'Asha', 'roll': 1, 'grades': [{'areaId': 1, 'grade': 'O'}]},
          {'id': 2, 'name': 'Ravi', 'roll': 2, 'grades': <Object>[]},
        ],
      });

  @override
  Future<void> saveAreaGrades(int examId, int classId, List<AreaRow> rows) async =>
      saved = {for (final r in rows) r.studentId: {for (final a in r.changed) a: r.grades[a]}};
}

Future<void> _open(WidgetTester tester, _FakeExams api) async {
  tester.view.physicalSize = const Size(360, 740);
  tester.view.devicePixelRatio = 1;
  addTearDown(tester.view.reset);
  await tester.pumpWidget(ProviderScope(
    overrides: [examsRepositoryProvider.overrideWithValue(api)],
    child: const MaterialApp(home: ExamsScreen()),
  ));
  await tester.pumpAndSettle();
}

void main() {
  testWidgets('co-curricular grades: choose, take off, save only the changes', (tester) async {
    final api = _FakeExams();
    await _open(tester, api);
    await tester.tap(find.text('Co-curricular'));
    await tester.pumpAndSettle();
    expect(find.textContaining('1 of 2 graded'), findsOneWidget);
    // "O" is no longer one of the school's letters, but Asha's saved grade still shows
    await tester.tap(find.widgetWithText(ChoiceChip, 'O'));
    await tester.tap(find.widgetWithText(ChoiceChip, 'A+').last);
    await tester.pumpAndSettle();
    await tester.tap(find.text('Save grades'));
    await tester.pumpAndSettle();
    expect(api.saved, {1: {1: null}, 2: {1: 'A+'}});
    expect(find.text('No changes to save'), findsOneWidget);
  });

  testWidgets('a subject teacher: own subjects only, no attendance and no results', (tester) async {
    await _open(tester, _FakeExams(full: false));
    expect(find.text('Telugu'), findsOneWidget);
    expect(find.text('Attendance'), findsNothing);
    expect(find.text('Results'), findsNothing);
    expect(find.textContaining('Karate (6th-A)'), findsOneWidget);
  });

  testWidgets('a sports teacher without exam subjects goes straight to the grades', (tester) async {
    await _open(tester, _FakeExams(full: false, subjects: false));
    expect(find.textContaining('of 2 graded'), findsOneWidget);
  });
}
