import 'package:dio/dio.dart';
import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:hrms_mobile/features/school/data/bus.dart';
import 'package:hrms_mobile/features/school/presentation/bus_screens.dart';

Map<String, dynamic> _kid(int id, String name, {bool absent = false, String? on, String? off}) => {
      'studentId': id, 'fullName': name, 'className': '1st-A', 'absent': absent, 'onAt': on, 'offAt': off,
      'parents': [{'name': 'Imran', 'relation': 'Father', 'phone': '+919876500001'}],
    };

/// Keeps the marks like the server does.
class _Fake extends BusRepository {
  _Fake() : super(Dio());
  final kids = [_kid(1, 'Asiya'), _kid(2, 'Bala', absent: true)];
  final calls = <String>[];
  bool fail = false;

  @override
  Future<BusTrip> trip(int routeId, String direction) async => BusTrip.fromJson({
        'routeName': 'North', 'busName': 'Bus 1', 'direction': direction,
        'stops': [{'name': 'Gate', 'time': '07:40', 'children': kids}],
      });

  @override
  Future<BusTrip> mark(int routeId, String direction, String action, List<int> studentIds) async {
    if (fail) throw Exception('no signal');
    calls.add('$action $studentIds');
    for (final k in kids.where((k) => studentIds.contains(k['studentId']))) {
      switch (action) {
        case 'On': k['onAt'] = '07:41';
        case 'Off': k['offAt'] = '08:05';
        case 'NotOn': k['onAt'] = null;
        case 'NotOff': k['offAt'] = null;
      }
    }
    return trip(routeId, direction);
  }

  @override
  Future<List<String>> end(int routeId, String direction, {bool checked = false}) async {
    calls.add('end $checked');
    return checked ? [] : [for (final k in kids) if (k['onAt'] != null && k['offAt'] == null) k['fullName'] as String];
  }
}

Future<void> _open(WidgetTester tester, _Fake fake) async {
  await tester.pumpWidget(ProviderScope(
    overrides: [busRepositoryProvider.overrideWithValue(fake)],
    child: MaterialApp(
      home: Builder(
        builder: (context) => TextButton(
          onPressed: () => Navigator.of(context).push(MaterialPageRoute<void>(builder: (_) => const BusTripScreen(routeId: 1, direction: 'Morning'))),
          child: const Text('open'),
        ),
      ),
    ),
  ));
  await tester.tap(find.text('open'));
  await tester.pumpAndSettle();
}

void main() {
  testWidgets('on, off, and a correction', (tester) async {
    final fake = _Fake();
    await _open(tester, fake);
    expect(find.text('Absent today'), findsOneWidget);
    expect(tester.widget<FilledButton>(find.widgetWithText(FilledButton, 'End trip')).onPressed, isNull, reason: 'nobody marked yet');
    await tester.tap(find.widgetWithText(FilledButton, 'On').first);
    await tester.pumpAndSettle();
    expect(find.text('1 on the bus now'), findsOneWidget);
    await tester.tap(find.widgetWithText(FilledButton, 'Off'));
    await tester.pumpAndSettle();
    expect(find.text('0 on the bus now'), findsOneWidget);
    await tester.tap(find.byTooltip('Correct a wrong tap'));
    await tester.pumpAndSettle();
    await tester.tap(find.text('Correct'));
    await tester.pumpAndSettle();
    expect(fake.calls, ['On [1]', 'Off [1]', 'NotOff [1]']);
  });

  testWidgets('a tap that fails is not shown as done', (tester) async {
    final fake = _Fake()..fail = true;
    await _open(tester, fake);
    await tester.tap(find.widgetWithText(FilledButton, 'On').first);
    await tester.pump();
    await tester.pump(const Duration(milliseconds: 400));
    expect(find.text('0 on the bus now'), findsOneWidget);
    expect(find.byType(SnackBar), findsOneWidget);
    expect(find.widgetWithText(FilledButton, 'On'), findsNWidgets(2));
  });

  testWidgets('ending with a child on the bus warns first', (tester) async {
    final fake = _Fake();
    await _open(tester, fake);
    await tester.tap(find.widgetWithText(FilledButton, 'On').first);
    await tester.pumpAndSettle();
    await tester.tap(find.text('End trip'));
    await tester.pumpAndSettle();
    expect(find.text('1 child is still on the bus'), findsOneWidget);
    await tester.tap(find.text('Go back'));
    await tester.pumpAndSettle();
    expect(fake.calls.last, 'end false');
    expect(find.text('Gate'), findsOneWidget, reason: 'still on the trip');
    await tester.tap(find.text('End trip'));
    await tester.pumpAndSettle();
    await tester.tap(find.text('Bus is empty, end trip'));
    await tester.pumpAndSettle();
    expect(fake.calls.last, 'end true');
    expect(find.text('open'), findsOneWidget);
  });

  testWidgets('all off at school', (tester) async {
    final fake = _Fake();
    for (final k in fake.kids) { k['onAt'] = '07:41'; }
    await _open(tester, fake);
    await tester.tap(find.text('All off at school'));
    await tester.pumpAndSettle();
    await tester.tap(find.text('All off'));
    await tester.pumpAndSettle();
    expect(fake.calls, ['Off [1, 2]']);
    expect(find.text('0 on the bus now'), findsOneWidget);
  });

  testWidgets("parents: attendant's number, the driver's name only, one way", (tester) async {
    await tester.pumpWidget(MaterialApp(
      home: Scaffold(
        body: BusWays(
          bus: ChildBus.fromJson({
            'morning': {
              'stop': 'Gate', 'time': '07:40', 'route': 'North', 'busName': 'Bus 1', 'busNumber': 'TS 1', 'onAt': '07:41', 'offAt': null,
              'people': [{'role': 'Attendant', 'name': 'Asha', 'phone': '+919000000002'}, {'role': 'Driver', 'name': 'Dev', 'phone': null}],
            },
            'evening': null, 'attendance': true,
          }),
        ),
      ),
    ));
    expect(find.byTooltip('Call Asha'), findsOneWidget);
    expect(find.byTooltip('Call Dev'), findsNothing);
    expect(find.textContaining('On the bus since'), findsOneWidget);
    expect(find.text('Not on the school bus this way.'), findsOneWidget);
  });
}
