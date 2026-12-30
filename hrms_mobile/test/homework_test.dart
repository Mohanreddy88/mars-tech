import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:hrms_mobile/features/school/data/homework.dart';
import 'package:hrms_mobile/features/school/presentation/child_homework_screen.dart';
import 'package:hrms_mobile/features/school/presentation/homework_screen.dart';
import 'package:hrms_mobile/features/school/presentation/homework_widgets.dart';

HomeworkDay _day() => HomeworkDay.fromJson({
      'date': '2026-12-29', 'today': '2026-12-29', 'nextSchoolDay': '2026-12-30', 'maxDate': '2027-01-28',
      'isSchoolDay': true, 'noticeAt': '16:30',
      'classes': [
        {
          'id': 1, 'name': '5-A', 'anySubject': true, 'subjects': ['Maths', 'Telugu'],
          'rows': [
            {'id': 7, 'classId': 1, 'date': '2026-12-29', 'subject': 'Maths', 'text': 'Page 42', 'dueDate': '2026-12-30',
              'createdByName': 'Leela', 'told': true, 'canEdit': true, 'files': []},
          ],
        },
        {'id': 2, 'name': '5-B', 'anySubject': false, 'subjects': ['maths'], 'rows': []},
        {'id': 3, 'name': '6-A', 'anySubject': true, 'subjects': [], 'rows': []},
      ],
    });

void main() {
  test('subjects: a subject teacher\'s class limits the choice', () {
    final c = _day().classes;
    expect(homeworkSubjects([c[0]]), ['Maths', 'Telugu']);
    expect(homeworkSubjects([c[0], c[1]]), ['maths']);
    expect(homeworkSubjects([c[2]]), isEmpty);
  });

  test('clock12', () {
    expect([clock12('16:30'), clock12('00:05'), clock12('12:00')], ['4:30 pm', '12:05 am', '12:00 pm']);
  });

  testWidgets('staff day: homework, and only classes they look after are listed without', (tester) async {
    await tester.pumpWidget(ProviderScope(
      overrides: [homeworkDayProvider.overrideWith((ref, date) async => _day())],
      child: const MaterialApp(home: HomeworkScreen()),
    ));
    await tester.pumpAndSettle();
    expect(find.text('Page 42'), findsOneWidget);
    expect(find.textContaining('4:30 pm'), findsOneWidget);
    expect(find.text('6-A'), findsOneWidget);
    expect(find.text('5-B'), findsNothing);
  });

  testWidgets('editor: no subjects list means the name is typed; missing text is refused', (tester) async {
    await tester.pumpWidget(ProviderScope(child: MaterialApp(home: HomeworkEditor(day: _day(), classId: 3))));
    expect(find.text('Subject name'), findsOneWidget);
    await tester.enterText(find.widgetWithText(TextField, 'Subject name'), 'Art');
    await tester.tap(find.text('Save'));
    await tester.pump();
    expect(find.text('Write the homework.'), findsOneWidget);
  });

  testWidgets('parent card shows the due day and the tick', (tester) async {
    final h = HomeworkItem.fromJson({'id': 7, 'date': '2026-12-29', 'subject': 'Maths', 'text': 'Page 42', 'dueDate': '2026-12-30',
      'teacher': 'Leela', 'done': true, 'files': []});
    await tester.pumpWidget(ProviderScope(
        child: MaterialApp(home: Scaffold(body: ChildHomeworkCard(item: h, childId: 1, today: '2026-12-29')))));
    expect(find.text('Due tomorrow'), findsOneWidget);
    expect(find.textContaining('Leela'), findsOneWidget);
    expect(tester.widget<Checkbox>(find.byType(Checkbox)).value, isTrue);
  });
}
