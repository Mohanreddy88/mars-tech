import 'package:dio/dio.dart';
import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:hrms_mobile/features/school/data/library.dart';
import 'package:hrms_mobile/features/school/data/school_models.dart';
import 'package:hrms_mobile/features/school/data/school_repository.dart';
import 'package:hrms_mobile/features/school/presentation/code_scanner.dart';
import 'package:hrms_mobile/features/school/presentation/library_screens.dart';

const _loan = {
  'id': 5, 'title': 'Panchatantra', 'accessionNo': '12', 'author': 'Vishnu Sharma', 'person': 'Asiya Begum', 'personKind': 'child', 'personId': 1,
  'className': '3rd-A', 'givenOn': '2026-12-20', 'dueOn': '2026-12-28', 'daysLate': 2,
};
Map<String, dynamic> _asiya(List<Map<String, dynamic>> loans) =>
    {'kind': 'child', 'id': 1, 'name': 'Asiya Begum', 'detail': '3rd-A · 104', 'most': 2, 'dueOn': '2027-01-06', 'loans': loans, 'reserved': <String>[]};

class _Fake extends LibraryRepository {
  _Fake({this.limit = false}) : super(Dio());

  /// The child is at the limit: giving asks first.
  final bool limit;
  final log = <String>[];

  @override
  Future<({LibraryPerson? person, LibraryCopy? copy})> scan(String code, String want) async {
    log.add('scan $code $want');
    if (code.contains('Adm No:')) return (person: LibraryPerson.fromJson(_asiya([_loan])), copy: null);
    final out = code == '12';
    return (
      person: null,
      copy: LibraryCopy.fromJson({
        'id': out ? 40 : 41, 'title': out ? 'Panchatantra' : 'Tenali Raman', 'accessionNo': out ? '12' : '13', 'status': out ? 'Out' : 'In', 'loan': out ? _loan : null, 'waiting': <String>[],
      })
    );
  }

  @override
  Future<List<LibraryPerson>> people(String q) async => [LibraryPerson.fromJson(const {'kind': 'child', 'id': 1, 'name': 'Asiya Begum', 'detail': '3rd-A · 104'})];

  @override
  Future<LibraryPerson> person(String kind, int id) async => LibraryPerson.fromJson(_asiya([_loan]));

  @override
  Future<LibraryPerson> give(int copyId, LibraryPerson p, {bool confirm = false}) async {
    log.add('give $copyId ${p.kind} ${p.id} $confirm');
    if (limit && !confirm) throw const ConfirmGive('Asiya Begum has 2 books already, the most allowed.');
    return LibraryPerson.fromJson(_asiya([_loan, {..._loan, 'id': 6, 'title': 'Tenali Raman', 'daysLate': 0}]));
  }

  @override
  Future<BookReturned> takeBack(int loanId) async {
    log.add('back $loanId');
    return (title: 'Panchatantra', person: 'Asiya Begum', daysLate: 2, keepFor: 'Ravi');
  }

  @override
  Future<({int total, List<LibraryBook> rows})> books(String q) async => (
        total: 60,
        rows: [LibraryBook.fromJson({'id': 1, 'title': q.isEmpty ? 'Atlas' : 'Found: $q', 'author': 'Oxford', 'category': 'Reference', 'shelf': 'B2', 'copies': 3, 'free': 1})]
      );

  @override
  Future<List<LibraryCopy>> copies(int bookId) async => [
        LibraryCopy.fromJson(const {'id': 1, 'accessionNo': '7', 'status': 'In'}),
        LibraryCopy.fromJson(const {'id': 2, 'accessionNo': '8', 'status': 'Out', 'loan': _loan}),
      ];

  static final _reader = ReaderBooks.fromJson(const {
    'now': [_loan],
    'before': [{'id': 1, 'title': 'Akbar and Birbal', 'author': null, 'givenOn': '2026-11-02', 'returnedOn': '2026-11-09'}],
  });
  @override
  Future<ReaderBooks> child(int studentId) async { log.add('child $studentId'); return _reader; }
  @override
  Future<ReaderBooks> mine() async => const ReaderBooks();
  @override
  Future<List<ClassReader>> classBooks(int classId) async => [(id: 1, name: 'Asiya Begum', loans: [LibraryLoan.fromJson(_loan)]), (id: 2, name: 'Ravi', loans: const [])];
}

Future<void> _open(WidgetTester tester, _Fake fake, Widget screen, {List<String?> scans = const [], SchoolMe? me}) async {
  tester.view.physicalSize = const Size(1080, 2900);
  tester.view.devicePixelRatio = 2.6;
  addTearDown(tester.view.reset);
  final next = [...scans];
  await tester.pumpWidget(ProviderScope(
    overrides: [
      libraryRepositoryProvider.overrideWithValue(fake),
      codeScannerProvider.overrideWithValue((_, __) async => next.removeAt(0)),
      schoolMeProvider.overrideWith((ref) async => me ?? SchoolMe.off),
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
  const card = 'KT School\nAsiya Begum\nAdm No: 104';

  testWidgets('scan the ID card, scan the book, give it', (tester) async {
    final fake = _Fake();
    await _open(tester, fake, const LibraryScreen(), scans: [card, 'LIB:41']);
    await _tap(tester, find.byTooltip('Scan the ID card'));
    expect(find.textContaining('1 of 2 books'), findsOneWidget);
    expect(find.text('2 days late'), findsOneWidget);
    await _tap(tester, find.text('Scan the book'));
    await _tap(tester, find.textContaining('Give to Asiya Begum'));
    expect(fake.log, ['scan $card person', 'scan LIB:41 book', 'give 41 child 1 false']);
    expect(find.text('Tenali Raman is given to Asiya Begum.'), findsOneWidget);
    expect(find.textContaining('2 of 2 books'), findsOneWidget);
  });

  testWidgets('over the limit it asks first; "Don\'t give" gives nothing', (tester) async {
    final fake = _Fake(limit: true);
    await _open(tester, fake, const LibraryScreen(), scans: [card, 'LIB:41']);
    await _tap(tester, find.byTooltip('Scan the ID card'));
    await _tap(tester, find.text('Scan the book'));
    await _tap(tester, find.textContaining('Give to Asiya Begum'));
    expect(find.textContaining('the most allowed'), findsOneWidget);
    await _tap(tester, find.text('Don\'t give'));
    expect(fake.log.last, 'give 41 child 1 false');
    await _tap(tester, find.textContaining('Give to Asiya Begum'));
    await _tap(tester, find.text('Give the book'));
    expect(fake.log.last, 'give 41 child 1 true');
    expect(find.text('Tenali Raman is given to Asiya Begum.'), findsOneWidget);
  });

  testWidgets('a typed number is enough to take a book back, and says who reserved it', (tester) async {
    final fake = _Fake();
    await _open(tester, fake, const LibraryScreen());
    await tester.enterText(find.widgetWithText(TextField, 'Or type the book number'), '12');
    await tester.testTextInput.receiveAction(TextInputAction.search);
    await tester.pumpAndSettle();
    expect(find.textContaining('With Asiya Begum (3rd-A)'), findsOneWidget);
    await _tap(tester, find.text('Take back'));
    expect(fake.log, ['scan 12 book', 'back 5']);
    expect(find.text('Panchatantra is back from Asiya Begum, 2 days late.'), findsOneWidget);
    expect(find.textContaining('Keep it aside for Ravi'), findsOneWidget);
  });

  testWidgets('closing the camera does nothing; a name can be typed instead', (tester) async {
    final fake = _Fake();
    await _open(tester, fake, const LibraryScreen(), scans: [null]);
    await _tap(tester, find.byTooltip('Scan the ID card'));
    expect(fake.log, isEmpty);
    await tester.enterText(find.widgetWithText(TextField, 'Name or number'), 'asi');
    await tester.pump(const Duration(milliseconds: 350));
    await tester.pumpAndSettle();
    await _tap(tester, find.text('Asiya Begum'));
    expect(find.textContaining('1 of 2 books'), findsOneWidget);
  });

  testWidgets('books: search, and who has each copy', (tester) async {
    await _open(tester, _Fake(), const LibraryScreen());
    await _tap(tester, find.text('Books'));
    expect(find.text('Atlas'), findsOneWidget);
    expect(find.text('1 of 3 in'), findsOneWidget);
    expect(find.textContaining('1 of 60 books are shown'), findsOneWidget);
    await tester.enterText(find.byType(TextField), 'raman');
    await tester.pump(const Duration(milliseconds: 350));
    await tester.pumpAndSettle();
    await _tap(tester, find.text('Found: raman'));
    expect(find.text('No. 8'), findsOneWidget);
    expect(find.textContaining('Asiya Begum · 3rd-A'), findsOneWidget);
  });

  testWidgets('a parent sees the books at home, late ones, and earlier ones', (tester) async {
    final fake = _Fake();
    await _open(tester, fake, const ChildLibraryScreen(childId: 1));
    expect(fake.log, ['child 1']);
    expect(find.text('Panchatantra'), findsOneWidget);
    expect(find.text('2 days late'), findsOneWidget);
    expect(find.text('Akbar and Birbal'), findsOneWidget);
  });

  testWidgets('a class teacher sees their own books and the class\'s books', (tester) async {
    await _open(tester, _Fake(), const MyLibraryScreen(),
        me: SchoolMe.fromJson(const {'enabled': true, 'isTeacher': true, 'libraryBooks': true, 'classes': [{'id': 3, 'name': '3rd-A'}]}));
    expect(find.text('You have no library books.'), findsOneWidget);
    expect(find.text('CLASS 3RD-A'), findsOneWidget);
    expect(find.text('Asiya Begum'), findsOneWidget);
    expect(find.text('Ravi'), findsNothing);
  });
}
