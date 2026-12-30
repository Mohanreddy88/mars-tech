import 'package:dio/dio.dart';
import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:hrms_mobile/features/school/data/expenses.dart';
import 'package:hrms_mobile/features/school/presentation/expenses_screens.dart';

class _Fake extends ExpensesRepository {
  _Fake({this.admin = true, this.branches = false, this.started = true}) : super(Dio());
  final bool admin;
  final bool branches;
  final bool started;
  final added = <Map<String, Object?>>[];
  final months = <String>[];

  @override
  Future<ExpenseOptions> options() async => ExpenseOptions.fromJson({
        'today': '2026-12-30', 'isAdmin': admin, 'methods': moneyMethods,
        'types': [
          {'id': 1, 'kind': 'Expense', 'name': 'Diesel', 'isActive': true},
          {'id': 2, 'kind': 'Expense', 'name': 'Old type', 'isActive': false},
          {'id': 3, 'kind': 'Income', 'name': 'Hall rent', 'isActive': true},
        ],
        'buses': [
          {'id': 7, 'name': 'Bus 1', 'number': 'TS09', 'branchId': branches ? 1 : null, 'isActive': true},
          {'id': 8, 'name': 'Bus 2', 'number': 'TS10', 'branchId': branches ? 2 : null, 'isActive': true},
        ],
        'branches': [if (branches) ...[{'id': 1, 'name': 'Kukatpally'}, {'id': 2, 'name': 'Miyapur'}]],
      });

  @override
  Future<ExpenseList> list({required String from, required String to}) async {
    months.add('$from $to');
    return ExpenseList.fromJson({
      'total': 500, 'count': 2,
      'rows': [
        {'id': 1, 'voucherNo': 'EXP-1', 'date': '2026-12-29', 'type': 'Diesel', 'amount': 500, 'method': 'Cash', 'party': 'HP Pump', 'hasFile': true, 'status': 'Active'},
        {'id': 2, 'voucherNo': 'EXP-2', 'date': '2026-12-28', 'type': 'Diesel', 'amount': 90, 'method': 'UPI', 'party': 'Pump', 'status': 'Cancelled', 'cancelReason': 'Entered twice'},
      ],
    });
  }

  @override
  Future<ExpenseRec> add({int? branchId, required String date, required int typeId, required double amount, required String party, required String method,
      String? reference, String? note, int? busId}) async {
    added.add({'branch': branchId, 'date': date, 'type': typeId, 'amount': amount, 'party': party, 'method': method, 'reference': reference, 'bus': busId});
    return ExpenseRec.fromJson(const {'id': 9, 'voucherNo': 'EXP-9'});
  }

  @override
  Future<DayMoney> today(int? branchId) async => DayMoney.fromJson(started
      ? {
          'started': true, 'date': '2026-12-30', 'opening': 1000, 'cashIn': 700, 'cashOut': 200, 'cash': 1500, 'moneyIn': 5700, 'moneyOut': 250,
          'linesIn': [{'title': 'Asiya, 1st-A', 'refNo': 'RCP-1', 'method': 'UPI', 'amount': 5000, 'isIn': true}],
          'linesOut': [{'title': 'Diesel', 'refNo': 'EXP-1', 'method': 'Cash', 'amount': 200, 'isIn': false}],
          'chequesWaiting': {'count': 1, 'total': 3000}, 'closing': null,
        }
      : {'started': false});
}

Future<void> _open(WidgetTester tester, _Fake fake) async {
  tester.view.physicalSize = const Size(1080, 2700);
  tester.view.devicePixelRatio = 2.6;
  addTearDown(tester.view.reset);
  await tester.pumpWidget(ProviderScope(
    overrides: [expensesRepositoryProvider.overrideWithValue(fake)],
    child: const MaterialApp(home: ExpensesScreen()),
  ));
  await tester.pumpAndSettle();
}

Future<void> _choose(WidgetTester tester, String box, String item) async {
  await tester.tap(find.text(box));
  await tester.pumpAndSettle();
  await tester.tap(find.text(item).last);
  await tester.pumpAndSettle();
}

Future<void> _save(WidgetTester tester) async {
  await tester.tap(find.widgetWithText(FilledButton, 'Save'));
  await tester.pumpAndSettle();
}

void main() {
  testWidgets('admins see today\'s cash, money in and money out', (tester) async {
    await _open(tester, _Fake());
    expect(find.textContaining('1,500'), findsOneWidget);
    expect(find.textContaining('5,700'), findsOneWidget);
    expect(find.text('Asiya, 1st-A'), findsOneWidget);
    expect(find.textContaining('1 cheque waiting to clear, not counted'), findsOneWidget);
  });

  testWidgets('a day book that was not started says what to do', (tester) async {
    await _open(tester, _Fake(started: false));
    expect(find.textContaining('has not been started'), findsOneWidget);
  });

  testWidgets('staff see only their list, month by month', (tester) async {
    final fake = _Fake(admin: false);
    await _open(tester, fake);
    expect(find.text('Today'), findsNothing);
    expect(find.text('Cancelled'), findsOneWidget);
    expect(fake.months, ['2026-12-01 2026-12-31']);
    await tester.tap(find.byTooltip('Month before'));
    await tester.pumpAndSettle();
    expect(find.text('November 2026'), findsOneWidget);
    expect(fake.months.last, '2026-11-01 2026-11-30');
  });

  testWidgets('one expense shows its bill; a cancelled one its reason and no attach button', (tester) async {
    await _open(tester, _Fake(admin: false));
    await tester.tap(find.text('Diesel').first);
    await tester.pumpAndSettle();
    expect(find.text('See the bill'), findsOneWidget);
    expect(find.text('Change the bill'), findsOneWidget);
    await tester.tapAt(const Offset(10, 60));
    await tester.pumpAndSettle();
    await tester.tap(find.text('Diesel').last);
    await tester.pumpAndSettle();
    expect(find.text('Entered twice'), findsOneWidget);
    expect(find.text('Attach the bill'), findsNothing);
  });

  testWidgets('adding: says what is missing, then saves once', (tester) async {
    final fake = _Fake(admin: false);
    await _open(tester, fake);
    await tester.tap(find.text('Add expense'));
    await tester.pumpAndSettle();
    await _save(tester);
    expect(find.text('Enter the amount.'), findsOneWidget);
    await tester.enterText(find.widgetWithText(TextField, 'Amount (₹)'), '1250.50');
    await _choose(tester, 'What it was for', 'Diesel');
    await _save(tester);
    expect(find.text('Enter who was paid.'), findsOneWidget);
    await tester.enterText(find.widgetWithText(TextField, 'Paid to'), ' HP Pump ');
    await tester.tap(find.text('Cheque'));
    await tester.pumpAndSettle();
    await tester.enterText(find.widgetWithText(TextField, 'Cheque number'), '12345');
    await _save(tester);
    expect(find.text('Enter the 6-digit cheque number.'), findsOneWidget);
    expect(fake.added, isEmpty);
    await tester.enterText(find.widgetWithText(TextField, 'Cheque number'), '123456');
    await _save(tester);
    expect(fake.added, [
      {'branch': null, 'date': '2026-12-30', 'type': 1, 'amount': 1250.5, 'party': 'HP Pump', 'method': 'Cheque', 'reference': '123456', 'bus': null},
    ]);
    expect(find.textContaining('EXP-9'), findsOneWidget);
    expect(find.text('What it was for'), findsNothing, reason: 'back on the list');
  });

  testWidgets('only types in use, and only the chosen branch\'s buses', (tester) async {
    final fake = _Fake(admin: false, branches: true);
    await _open(tester, fake);
    await tester.tap(find.text('Add expense'));
    await tester.pumpAndSettle();
    await _save(tester);
    expect(find.text('Choose the branch.'), findsOneWidget);
    expect(find.textContaining('School bus'), findsNothing);
    await _choose(tester, 'Branch', 'Miyapur');
    await tester.tap(find.text('What it was for'));
    await tester.pumpAndSettle();
    expect(find.text('Old type'), findsNothing);
    expect(find.text('Hall rent'), findsNothing);
    await tester.tap(find.text('Diesel').last);
    await tester.pumpAndSettle();
    await tester.tap(find.text('Not for a bus'));
    await tester.pumpAndSettle();
    expect(find.text('Bus 1 (TS09)'), findsNothing);
    expect(find.text('Bus 2 (TS10)'), findsWidgets);
  });
}
