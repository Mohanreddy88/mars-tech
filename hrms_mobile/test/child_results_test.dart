import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:hrms_mobile/features/school/data/exams.dart';
import 'package:hrms_mobile/features/school/presentation/child_results_screen.dart';

Widget _card(Map<String, dynamic> json) => ProviderScope(
      child: MaterialApp(
        home: Scaffold(
          body: SingleChildScrollView(
            child: ExamResultCard(exam: ChildExamResult.fromJson(json), childId: 1, childName: 'Asiya'),
          ),
        ),
      ),
    );

void main() {
  testWidgets('a ready result shows marks, grade, remark and the progress card', (tester) async {
    await tester.pumpWidget(_card({
      'id': 1, 'name': 'FA-1', 'publishedAt': '2026-07-12T05:00:00', 'state': 'Ready',
      'result': {
        'studentId': 1, 'fullName': 'Asiya', 'total': 45, 'maxTotal': 50, 'percent': 90, 'grade': 'A2', 'gpa': 9,
        'complete': true, 'rank': null, 'remark': 'Very good',
        'subjects': [{'subjectId': 1, 'subject': 'Telugu', 'marks': 45, 'maxMarks': 50, 'grade': 'A2'}],
      },
    }));
    expect(find.text('45/50'), findsOneWidget);
    expect(find.textContaining('Very good'), findsOneWidget);
    expect(find.text('Progress card'), findsOneWidget);
    expect(find.text('Rank in class'), findsNothing);
  });

  testWidgets('fees due: the amount and Pay fees, no marks and no card', (tester) async {
    await tester.pumpWidget(_card({'id': 1, 'name': 'FA-1', 'state': 'FeesDue', 'feesDue': 12000, 'canPay': true}));
    expect(find.textContaining('12,000.00'), findsOneWidget);
    expect(find.text('Pay fees'), findsOneWidget);
    expect(find.text('Progress card'), findsNothing);
  });

  testWidgets('fees not on the Fees page: contact the office', (tester) async {
    await tester.pumpWidget(_card({'id': 1, 'name': 'FA-1', 'state': 'FeesDue', 'feesDue': 500, 'canPay': false}));
    expect(find.textContaining('Contact the school office'), findsOneWidget);
    expect(find.text('Pay fees'), findsNothing);
  });
}
