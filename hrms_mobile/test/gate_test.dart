import 'dart:convert';
import 'dart:typed_data';

import 'package:dio/dio.dart';
import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:hrms_mobile/core/router/app_router.dart';
import 'package:hrms_mobile/features/school/data/gate.dart';
import 'package:hrms_mobile/features/school/data/school_models.dart';
import 'package:hrms_mobile/features/school/data/school_repository.dart';
import 'package:hrms_mobile/features/school/presentation/code_scanner.dart';
import 'package:hrms_mobile/features/school/presentation/gate_forms.dart';
import 'package:hrms_mobile/features/school/presentation/gate_screens.dart';

Map<String, dynamic> _visit(int id, String name, String status, [Map<String, dynamic> more = const {}]) => {
      'id': id, 'passNo': 'VIS-261230-000$id', 'date': '2026-12-30', 'status': status, 'name': name, 'phone': '+919876500001', 'purpose': 'Meeting', 'host': 'Rani Devi', 'people': 1,
      'arrivedAt': '10:05', 'inAt': status == 'Inside' ? '10:10' : null, ...more,
    };
Map<String, dynamic> _pass(int id, String status, [Map<String, dynamic> more = const {}]) => {
      'id': id, 'passNo': 'OUT-261230-000$id', 'date': '2026-12-30', 'kind': 'Child', 'status': status, 'studentId': 1, 'person': 'Asiya Begum', 'className': '3rd-A', 'reason': 'Fever',
      'collector': 'Khaleel', 'collectorAs': 'Father', 'collectorPhone': '+919876500002', 'willReturn': false, 'byId': 7, ...more,
    };

final _photo = base64Decode('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==');

class _Fake extends GateRepository {
  _Fake({this.lists = const {}, this.known = const {}, this.admin = false, this.photoRequired = false, this.found}) : super(Dio());
  final Map<String, dynamic> lists;
  final Map<String, dynamic> known;
  final bool admin;
  final bool photoRequired;
  final ({GateVisit? visit, GatePass? pass})? found;
  final log = <String>[];

  @override
  Future<GateOverview> overview() async => GateOverview.fromJson({
        'today': '2026-12-30', 'isAdmin': admin, 'approval': true, 'photoRequired': photoRequired, 'purposes': ['Meeting', 'Delivery'],
        'hosts': [{'id': 4, 'name': 'Rani Devi', 'detail': 'Teacher'}], 'branches': <dynamic>[], ...lists,
      });
  @override
  Future<GatePerson> person(String phone) async { log.add('person $phone'); return GatePerson.fromJson(known); }
  @override
  Future<({GateVisit? visit, GatePass? pass})> scan(String code) async { log.add('scan $code'); return found!; }
  @override
  Future<GateVisit> arrive(Map<String, dynamic> v, Uint8List? photo) async {
    log.add('arrive ${v['phone']} ${v['name']} ${v['purpose']} host ${v['hostId']} child ${v['studentId']} x${v['people']} photo ${photo != null}');
    return GateVisit.fromJson(_visit(1, v['name'] as String, 'Waiting'));
  }
  @override
  Future<GateVisit> letIn(int id, [Map<String, dynamic> v = const {}, Uint8List? photo]) async { log.add('in $id ${v['people']} photo ${photo != null}'); return GateVisit.fromJson(_visit(id, 'Ravi', 'Inside')); }
  @override
  Future<void> left(int id) async => log.add('left $id');
  @override
  Future<void> close(int id) async => log.add('close $id');
  @override
  Future<Uint8List> photo(int id) async => _photo;
  @override
  Future<GateMine> mine() async => GateMine.fromJson({'today': '2026-12-30', 'linked': true, 'purposes': ['Meeting'], 'passes': false, ...lists});
  @override
  Future<void> answer(int id, String answer, String? note) async => log.add('answer $id $answer $note');
  @override
  Future<GateVisit> announce(Map<String, dynamic> v) async { log.add('announce ${v['phone']} ${v['name']} ${v['date']} host ${v['hostId']}'); return GateVisit.fromJson(_visit(9, v['name'] as String, 'Expected')); }
  @override
  Future<void> cancelExpected(int id) async => log.add('notcoming $id');
  @override
  Future<List<GatePass>> passes() async => [GatePass.fromJson(_pass(3, 'Approved')), GatePass.fromJson(_pass(4, 'Approved', {'person': 'Other child', 'byId': 99}))];
  @override
  Future<List<GateChild>> children(String q) async { log.add('children $q'); return [(id: 1, name: 'Asiya Begum', detail: '3rd-A · 104'), (id: 2, name: 'Bina', detail: '3rd-A · 1040')]; }
  @override
  Future<List<Collector>> collectors(int studentId) async => [(key: 'parent:3', name: 'Khaleel', as: 'Father', phone: null), (key: 'pickup:5', name: 'Uncle Sami', as: 'Uncle', phone: null)];
  @override
  Future<GatePass> makePass(String kind, Map<String, dynamic> p) async {
    log.add('$kind ${p['studentId'] ?? p['employeeId']} ${p['collector'] ?? p['otherName'] ?? p['allowedBy']} ${p['otherPhone'] ?? '-'} ${p['reason']} ${p['willReturn']}');
    return GatePass.fromJson(_pass(5, p['otherName'] != null ? 'Pending' : 'Approved', {'kind': kind}));
  }
  @override
  Future<void> decide(int id, bool allow, String? note) async => log.add('decide $id $allow $note');
  @override
  Future<void> out(int id, String? collector) async => log.add('out $id $collector');
  @override
  Future<void> back(int id) async => log.add('back $id');
  @override
  Future<void> cancelPass(int id) async => log.add('cancel $id');
  @override
  Future<List<GatePass>> child(int studentId) async { log.add('child $studentId'); return [GatePass.fromJson(_pass(8, 'Out', {'outAt': '11:40'}))]; }
}

Future<void> _open(WidgetTester tester, _Fake fake, Widget screen, {String? scanned = 'VIS:2'}) async {
  tester.view.physicalSize = const Size(1080, 3400);
  tester.view.devicePixelRatio = 2.6;
  addTearDown(tester.view.reset);
  await tester.pumpWidget(ProviderScope(
    overrides: [
      gateRepositoryProvider.overrideWithValue(fake),
      codeScannerProvider.overrideWithValue((_, __) async => scanned),
      gateCameraProvider.overrideWithValue((_) async => _photo),
      schoolMeProvider.overrideWith((ref) async => SchoolMe.fromJson(const {'enabled': true, 'userId': 7})),
    ],
    child: MaterialApp(home: screen),
  ));
  await tester.pumpAndSettle();
}

Future<void> _tap(WidgetTester tester, Finder what) async {
  await tester.ensureVisible(what);
  await tester.tap(what);
  await tester.pumpAndSettle();
}

Finder _box(String label) => find.widgetWithText(TextField, label);

void main() {
  testWidgets('new visitor: the number fills in the parent and the child, the person met is asked', (tester) async {
    final fake = _Fake(known: {'name': 'Khaleel', 'isParent': true, 'children': [{'id': 1, 'name': 'Asiya Begum', 'className': '3rd-A'}]});
    await _open(tester, fake, const GateScreen());
    await _tap(tester, find.text('New visitor'));
    await _tap(tester, find.text('Let in'));
    expect(find.text('Enter the 10-digit mobile number.'), findsOneWidget);
    await tester.enterText(_box('Mobile number'), '9876500001');
    await tester.pumpAndSettle();
    expect(find.text('Khaleel'), findsOneWidget);
    expect(find.text('A parent of the school.'), findsOneWidget);
    expect(find.text('Asiya Begum (3rd-A)'), findsOneWidget);
    await _tap(tester, find.text('Photo (optional)'));
    await _tap(tester, find.text('Office'));
    await _tap(tester, find.text('Rani Devi'));
    await _tap(tester, find.text('Ask Rani Devi'));
    expect(fake.log, ['person 9876500001', 'arrive 9876500001 Khaleel Meeting host 4 child 1 x1 photo true']);
    expect(find.text('New visitor'), findsOneWidget);   // back on the gate page
  });

  testWidgets('a blocked person is written down, never let in', (tester) async {
    final fake = _Fake(known: {'name': 'Ravi', 'blocked': 'Shouted at the staff'}, photoRequired: true);
    await _open(tester, fake, const GateScreen());
    await _tap(tester, find.text('New visitor'));
    await tester.enterText(_box('Mobile number'), '9876500001');
    await tester.pumpAndSettle();
    expect(find.textContaining('Shouted at the staff'), findsOneWidget);
    expect(find.text('Let in'), findsNothing);
    await _tap(tester, find.text('Write down, don\'t let in'));
    expect(fake.log.last, startsWith('arrive 9876500001 Ravi'));
  });

  testWidgets('a number with an appointment opens that visit; the photo the school wants is asked for', (tester) async {
    final fake = _Fake(known: {'name': 'Ravi', 'expected': _visit(6, 'Ravi', 'Expected', {'people': 2})}, photoRequired: true);
    await _open(tester, fake, const GateScreen());
    await _tap(tester, find.text('New visitor'));
    await tester.enterText(_box('Mobile number'), '9876500001');
    await tester.pumpAndSettle();
    expect(find.text('The visitor has come'), findsOneWidget);
    await _tap(tester, find.text('Let in'));
    expect(find.text('Take a photo of the visitor first.'), findsOneWidget);
    expect(fake.log, ['person 9876500001']);
    await _tap(tester, find.text('Take a photo'));
    await _tap(tester, find.text('Let in'));
    expect(fake.log.last, 'in 6 2 photo true');
  });

  testWidgets('at the gate: let in, refused only for admins, went away', (tester) async {
    final fake = _Fake(lists: {'atGate': [_visit(1, 'Anil', 'Approved'), _visit(2, 'Bala', 'Waiting'), _visit(3, 'Chandu', 'Refused', {'answer': 'In class', 'answeredBy': 'Rani Devi'})]});
    await _open(tester, fake, const GateScreen());
    expect(find.text('Let in anyway'), findsNothing);
    expect(find.text('Rani Devi: In class'), findsOneWidget);
    await _tap(tester, find.text('Let in'));
    await _tap(tester, find.text('Let in without an answer'));
    await _tap(tester, find.text('Sent away'));
    expect(fake.log, ['in 1 null photo false', 'in 2 null photo false', 'close 3']);
  });

  testWidgets('scanning the pass of someone inside signs them out', (tester) async {
    final fake = _Fake(found: (visit: GateVisit.fromJson(_visit(2, 'Bala', 'Inside')), pass: null));
    await _open(tester, fake, const GateScreen());
    await _tap(tester, find.byTooltip('Scan a pass'));
    expect(fake.log, ['scan VIS:2', 'left 2']);
  });

  testWidgets('scanning a child\'s pass asks who has come', (tester) async {
    final fake = _Fake(found: (visit: null, pass: GatePass.fromJson(_pass(3, 'Approved'))));
    await _open(tester, fake, const GateScreen());
    await _tap(tester, find.byTooltip('Scan a pass'));
    expect(find.textContaining('Collected by Khaleel'), findsOneWidget);
    await _tap(tester, find.text('No, Khaleel is here'));
    await _tap(tester, find.text('Uncle Sami (Uncle)').last);
    await _tap(tester, find.text('The child leaves now'));
    expect(fake.log, ['scan VIS:2', 'out 3 pickup:5']);
  });

  testWidgets('a pass the office hasn\'t allowed: only someone on the list collects; the gate can\'t allow it', (tester) async {
    final fake = _Fake(lists: {'passes': [_pass(3, 'Pending', {'collector': 'Neighbour Raju', 'collectorAs': 'Neighbour'})], 'outNow': [_pass(5, 'Out', {'kind': 'Staff', 'person': 'Rani Devi', 'className': null, 'willReturn': true, 'outAt': '11:00'})]});
    await _open(tester, fake, const GateScreen(tab: 2));
    expect(find.text('Allow'), findsNothing);
    await _tap(tester, find.text('Back'));
    await _tap(tester, find.text('Someone else has come'));
    await _tap(tester, find.text('The child leaves now'));
    expect(fake.log, ['back 5']);   // nobody chosen yet
    await _tap(tester, find.text('Choose'));
    await _tap(tester, find.text('Khaleel (Father)').last);
    await _tap(tester, find.text('The child leaves now'));
    expect(fake.log.last, 'out 3 parent:3');
  });

  testWidgets('an admin allows or refuses with a reason', (tester) async {
    final fake = _Fake(admin: true, lists: {'passes': [_pass(3, 'Pending')]});
    await _open(tester, fake, const GateScreen(tab: 2));
    await _tap(tester, find.text('Refuse'));
    await tester.enterText(_box('Reason'), 'Mother said no');
    await tester.pumpAndSettle();
    await _tap(tester, find.widgetWithText(FilledButton, 'Refuse'));
    await _tap(tester, find.text('Allow'));
    await _tap(tester, find.descendant(of: find.byType(AlertDialog), matching: find.text('Allow')));
    expect(fake.log, ['decide 3 false Mother said no', 'decide 3 true null']);
  });

  testWidgets('a class teacher\'s pass: known person ready, someone else asks the office', (tester) async {
    final fake = _Fake();
    await _open(tester, fake, const GatePassForm(kind: 'Child'), scanned: 'Asiya\nAdm No: 104');
    await _tap(tester, find.byTooltip('Scan the ID card'));
    expect(find.text('Asiya Begum'), findsOneWidget);   // 104, not 1040
    await _tap(tester, find.text('Make the pass'));
    expect(find.text('Choose who collects the child.'), findsOneWidget);
    await _tap(tester, find.text('Someone else'));
    await tester.enterText(_box('Name of the person'), 'Raju');
    await tester.enterText(_box('Mobile number'), '9876500009');
    await tester.enterText(_box('Reason'), 'Fever');
    await _tap(tester, find.text('Ask the office'));
    expect(fake.log, ['children 104', 'Child 1 Raju 9876500009 Fever false']);
  });

  testWidgets('a staff member goes out: who allowed it is needed', (tester) async {
    final fake = _Fake();
    await _open(tester, fake, const GatePassForm(kind: 'Staff', hosts: [(id: 4, name: 'Rani Devi', detail: 'Teacher', branchId: null)]));
    await _tap(tester, find.text('Choose'));
    await _tap(tester, find.text('Rani Devi'));
    await tester.enterText(_box('Reason'), 'Bank');
    await _tap(tester, find.text('Goes out now'));
    expect(find.text('Enter who allowed it.'), findsOneWidget);
    await tester.enterText(_box('Allowed by'), 'Principal');
    await _tap(tester, find.text('Comes back today'));
    await _tap(tester, find.text('Goes out now'));
    expect(fake.log, ['Staff 4 Principal - Bank true']);
  });

  testWidgets('my visitors: answer with a message, and announce one', (tester) async {
    final fake = _Fake(lists: {'now': [_visit(2, 'Bala', 'Waiting')]});
    await _open(tester, fake, const MyVisitorsScreen());
    expect(find.text('Gate passes'), findsNothing);
    await _tap(tester, find.text('Send in'));
    await _tap(tester, find.text('Can\'t meet'));
    await tester.enterText(_box('Message to the gate (optional)'), 'Come tomorrow');
    await _tap(tester, find.text('Send'));
    await _tap(tester, find.text('Expected visitor'));
    expect(find.text('To meet'), findsNothing);
    await tester.enterText(_box('Mobile number'), '9876500005');
    await tester.enterText(_box('Name'), 'Suresh');
    await _tap(tester, find.text('Save'));
    expect(fake.log, ['answer 2 in null', 'answer 2 no Come tomorrow', 'announce 9876500005 Suresh 2026-12-30 host null']);
  });

  testWidgets('a class teacher sees gate passes and cancels only their own', (tester) async {
    final fake = _Fake(lists: {'passes': true});
    await _open(tester, fake, const MyVisitorsScreen(passes: true));
    expect(find.text('Other child'), findsOneWidget);
    expect(find.text('Cancel the pass'), findsOneWidget);
    await _tap(tester, find.text('Cancel the pass'));
    await _tap(tester, find.widgetWithText(FilledButton, 'Cancel the pass'));
    expect(fake.log, ['cancel 3']);
  });

  testWidgets('a parent sees when the child left early', (tester) async {
    final fake = _Fake();
    await _open(tester, fake, const ChildGateScreen(childId: 1));
    expect(fake.log, ['child 1']);
    expect(find.textContaining('11:40'), findsOneWidget);
    expect(find.text('With Khaleel (Father)'), findsOneWidget);
  });

  test('the gate pages', () => expect([Routes.schoolGate, Routes.schoolMyVisitors, Routes.schoolChildGate], ['/school/gate', '/school/my-visitors', '/school/child-gate']));
}
