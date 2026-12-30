import 'package:dio/dio.dart';
import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:hrms_mobile/features/school/data/school_models.dart';
import 'package:hrms_mobile/features/school/data/school_repository.dart';
import 'package:hrms_mobile/features/school/data/store.dart';
import 'package:hrms_mobile/features/school/presentation/code_scanner.dart';
import 'package:hrms_mobile/features/school/presentation/store_screens.dart';

Map<String, dynamic> _size(int id, String size, double price, int stock, {bool low = false}) => {'id': id, 'size': size, 'price': price, 'stock': stock, 'isActive': true, 'waiting': 0, 'low': low};
final _items = [
  {'id': 1, 'name': 'Shirt', 'category': 'Uniform', 'price': 350, 'forSale': true, 'isActive': true, 'sizes': [_size(11, '28', 350, 1), _size(12, '30', 380, 0, low: true)]},
  {'id': 2, 'name': 'Maths book', 'category': 'Books', 'price': 240, 'forSale': true, 'isActive': true, 'sizes': [_size(21, '', 240, 40)]},
  {'id': 3, 'name': 'Chalk', 'category': 'Other', 'price': 0, 'forSale': false, 'isActive': true, 'sizes': [_size(31, '', 0, 9)]},
];
const _sale = {
  'id': 9, 'saleNo': 'STR-202612-0009', 'date': '2026-12-20', 'person': 'Asiya Begum', 'total': 590, 'invoice': null,
  'lines': [{'id': 5, 'sizeId': 11, 'name': 'Shirt (28)', 'qty': 1, 'price': 350, 'waiting': 1, 'returned': 0}, {'id': 6, 'sizeId': 21, 'name': 'Maths book', 'qty': 1, 'price': 240, 'waiting': 0, 'returned': 0}],
};

class _Fake extends StoreRepository {
  _Fake({this.staff = false, this.sales = const []}) : super(Dio());
  final bool staff;
  final List<Map<String, dynamic>> sales;
  final log = <String>[];

  StoreBuyer get _who => StoreBuyer.fromJson({'kind': staff ? 'staff' : 'child', 'id': 1, 'name': 'Asiya Begum', 'detail': '3rd-A · 104', 'setIds': [1], 'sales': sales});

  @override
  Future<({List<String> methods, List<StoreItem> items, List<StoreSet> sets})> counter() async => (
        methods: ['Cash', 'UPI', 'Card', 'Bank transfer'],
        items: [for (final i in _items) StoreItem.fromJson(i)],
        sets: [
          StoreSet.fromJson(const {'id': 2, 'name': 'Other set', 'lines': <dynamic>[]}),
          StoreSet.fromJson(const {'id': 1, 'name': 'Class 3 set', 'lines': [{'itemId': 1, 'sizeId': null, 'qty': 2}, {'itemId': 2, 'sizeId': 21, 'qty': 1}]}),
        ],
      );
  @override
  Future<StoreBuyer> scanned(String code) async { log.add('scan $code'); return _who; }
  @override
  Future<List<StoreBuyer>> people(String q) async => [_who];
  @override
  Future<StoreBuyer> buyer(String kind, int id) async => _who;
  @override
  Future<StoreSale> sell(StoreBuyer p, List<CartLine> cart, {required String? method, String? reference, required String key}) async {
    log.add('sell ${p.kind} ${[for (final l in cart) '${l.size!.id}x${l.qty}/${l.waiting}'].join(',')} ${method ?? 'fees'} ${reference ?? '-'} ${cartTotal(cart)}');
    return StoreSale.fromJson({..._sale, 'invoice': method == null ? {'invoiceNo': 'INV-1', 'balance': 590} : null});
  }
  @override
  Future<List<StoreWaiting>> waiting() async => [
        (id: 5, item: 'Shirt (28)', person: 'Asiya Begum', className: '3rd-A', date: '2026-12-20', qty: 3, stock: 1),
        (id: 7, item: 'Shirt (30)', person: 'Ravi', className: null, date: '2026-12-21', qty: 1, stock: 0),
      ];
  @override
  Future<void> give(int lineId, int qty) async => log.add('give $lineId $qty');
  @override
  Future<List<StoreSale>> child(int studentId) async { log.add('child $studentId'); return [StoreSale.fromJson(_sale)]; }
}

Future<void> _open(WidgetTester tester, _Fake fake, Widget screen) async {
  tester.view.physicalSize = const Size(1080, 3400);
  tester.view.devicePixelRatio = 2.6;
  addTearDown(tester.view.reset);
  await tester.pumpWidget(ProviderScope(
    overrides: [
      storeRepositoryProvider.overrideWithValue(fake),
      codeScannerProvider.overrideWithValue((_, __) async => 'Adm No: 104'),
      schoolMeProvider.overrideWith((ref) async => SchoolMe.off),
    ],
    child: MaterialApp(home: screen),
  ));
  await tester.pumpAndSettle();
}

Future<void> _tap(WidgetTester tester, Finder what) async {
  await tester.tap(what);
  await tester.pumpAndSettle();
}

void main() {
  testWidgets('scan the child, add the class set, choose the size, pay by UPI', (tester) async {
    final fake = _Fake();
    await _open(tester, fake, const StoreScreen());
    await _tap(tester, find.byTooltip('Scan the ID card'));
    await _tap(tester, find.text('Class 3 set'));
    await _tap(tester, find.widgetWithText(FilledButton, 'Paid ${_money(tester)}'));
    expect(find.text('Choose the size of Shirt.'), findsOneWidget);
    expect(fake.log, ['scan Adm No: 104']);
    await tester.pump(const Duration(seconds: 6));
    await tester.pumpAndSettle();

    await _tap(tester, find.text('Choose size'));
    await _tap(tester, find.text('28'));
    expect(find.text('1 to be given later'), findsOneWidget);   // two wanted, one on the shelf
    await _tap(tester, find.text('Cash'));
    await _tap(tester, find.text('UPI').last);
    await tester.enterText(find.widgetWithText(TextField, 'Reference (optional)'), ' 4412 ');
    await _tap(tester, find.widgetWithText(FilledButton, 'Paid ${_money(tester)}'));
    await _tap(tester, find.text('Not yet'));
    expect(fake.log.length, 1);
    await _tap(tester, find.widgetWithText(FilledButton, 'Paid ${_money(tester)}'));
    await _tap(tester, find.text('Received'));
    expect(fake.log.last, 'sell child 11x2/1,21x1/0 UPI 4412 940.0');
    expect(find.textContaining('Paid. Sale STR-202612-0009'), findsOneWidget);
    expect(find.text('1 still to be given.'), findsOneWidget);
    await _tap(tester, find.text('Next person'));
    expect(find.text('Asiya Begum'), findsNothing);
    expect(find.text('Shirt'), findsNothing);
  });

  testWidgets('add one thing and put it on the fees; the same again counts up; own-use things are not sold', (tester) async {
    final fake = _Fake();
    await _open(tester, fake, const StoreScreen());
    await tester.enterText(find.widgetWithText(TextField, 'Name or number'), 'asi');
    await tester.pump(const Duration(milliseconds: 350));
    await tester.pumpAndSettle();
    await _tap(tester, find.text('Asiya Begum'));
    for (var i = 0; i < 2; i++) {
      await _tap(tester, find.text('Add something'));
      expect(find.text('Chalk'), findsNothing);
      await _tap(tester, find.textContaining('40 left'));
    }
    await _tap(tester, find.text('Add to fees'));
    await _tap(tester, find.textContaining('to the fees'));
    expect(fake.log, ['sell child 21x2/0 fees - 480.0']);
    expect(find.textContaining('invoice INV-1'), findsOneWidget);
  });

  testWidgets('staff can\'t put it on the fees', (tester) async {
    await _open(tester, _Fake(staff: true), const StoreScreen());
    await _tap(tester, find.byTooltip('Scan the ID card'));
    await _tap(tester, find.text('Class 3 set'));
    expect(find.text('Add to fees'), findsNothing);
  });

  testWidgets('what the child still waits for is handed over from the counter', (tester) async {
    final fake = _Fake(sales: [_sale]);
    await _open(tester, fake, const StoreScreen());
    await _tap(tester, find.byTooltip('Scan the ID card'));
    expect(find.text('Bought before, still to be given'), findsOneWidget);
    await _tap(tester, find.text('Give'));
    expect(fake.log.last, 'give 5 1');
  });

  testWidgets('to be given: only what is in stock, and only as many', (tester) async {
    final fake = _Fake();
    await _open(tester, fake, const StoreScreen(tab: 1));
    expect(find.text('Shirt (28) × 3'), findsOneWidget);
    expect(find.text('Out of stock'), findsOneWidget);
    await _tap(tester, find.text('Give 1'));
    expect(fake.log, ['give 5 1']);
  });

  testWidgets('a low-stock notice opens the low items only', (tester) async {
    await _open(tester, _Fake(), const StoreScreen(tab: 2, low: true));
    expect(find.text('Shirt'), findsOneWidget);
    expect(find.text('Maths book'), findsNothing);
    await _tap(tester, find.text('Low stock only'));
    expect(find.text('Maths book'), findsOneWidget);
    expect(find.textContaining('own use'), findsOneWidget);
  });

  testWidgets('a parent sees what was bought and what is still to be given', (tester) async {
    final fake = _Fake();
    await _open(tester, fake, const ChildStoreScreen(childId: 1));
    expect(fake.log, ['child 1']);
    expect(find.text('Shirt (28)'), findsOneWidget);
    expect(find.text('To be given'), findsOneWidget);
    expect(find.text('Paid'), findsOneWidget);
    expect(find.text('Receipt'), findsOneWidget);
  });
}

/// The amount on the pay button, whatever the currency of the test is.
String _money(WidgetTester tester) => tester.widgetList<Text>(find.descendant(of: find.byType(FilledButton), matching: find.byType(Text))).map((t) => t.data ?? '').firstWhere((t) => t.startsWith('Paid ')).substring(5);
