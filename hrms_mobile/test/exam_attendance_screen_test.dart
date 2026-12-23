import 'package:dio/dio.dart';
import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:hrms_mobile/features/school/data/exams.dart';
import 'package:hrms_mobile/features/school/presentation/exams_screen.dart';

class _FakeExams extends ExamsRepository {
  _FakeExams() : super(Dio());
  List<(int, int?, int?)>? saved;

  @override
  Future<MyExams> mine() async => MyExams.fromJson({
        'currentYear': {'name': '2026-27'},
        'isAdmin': true,
        'classes': [{'id': 5, 'name': '6th-A', 'children': 2}],
        'exams': [{'id': 9, 'name': 'SA-1', 'maxMarks': 100, 'isLocked': false, 'classIds': [5], 'papers': 0}],
        'subjects': [{'classId': 5, 'subjectId': 1, 'name': 'Telugu'}],
      });

  @override
  Future<MarkSheet> marks(int examId, int classId, int subjectId) async => MarkSheet.fromJson({
        'exam': {'id': 9, 'name': 'SA-1', 'maxMarks': 100},
        'students': [{'id': 1, 'name': 'Asha', 'roll': 1}],
      });

  @override
  Future<AttendanceSheet> attendance(int examId, int classId) async => AttendanceSheet.fromJson({
        'exam': {'id': 9, 'isLocked': false},
        'students': [
          {'id': 1, 'name': 'Venkata Lakshmi Narasimha Reddy', 'roll': 1, 'registerPresentDays': 40, 'registerWorkingDays': 45},
          {'id': 2, 'name': 'Ravi', 'roll': 2},
        ],
      });

  @override
  Future<void> saveAttendance(int examId, int classId, List<AttendanceRow> rows) async =>
      saved = [for (final r in rows) (r.studentId, r.present, r.working)];
}

void main() {
  testWidgets('Attendance chip: fill working days for all, type days present, save (small phone)', (tester) async {
    tester.view.physicalSize = const Size(360, 740);
    tester.view.devicePixelRatio = 1;
    addTearDown(tester.view.reset);
    final api = _FakeExams();
    await tester.pumpWidget(ProviderScope(
      overrides: [examsRepositoryProvider.overrideWithValue(api)],
      child: const MaterialApp(home: ExamsScreen()),
    ));
    await tester.pumpAndSettle();
    await tester.tap(find.text('Attendance'));
    await tester.pumpAndSettle();
    expect(find.text('Register: 40 / 45'), findsOneWidget);

    await tester.enterText(find.widgetWithText(TextField, 'Working days'), '100');
    await tester.tap(find.text('Fill for all'));
    await tester.pumpAndSettle();

    final present = find.widgetWithText(TextField, 'Present');
    await tester.enterText(present.first, '101');
    await tester.pumpAndSettle();
    expect(find.textContaining("can't be more"), findsOneWidget);
    await tester.enterText(present.first, '90');
    await tester.pumpAndSettle();
    await tester.tap(find.text('Save attendance'));
    await tester.pumpAndSettle();

    expect(api.saved, [(1, 90, 100)]); // Ravi has no days present yet: not sent
    expect(find.textContaining('1 without days present'), findsOneWidget);
    expect(find.text('No changes to save'), findsOneWidget);
  });
}
