import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:hrms_mobile/features/school/data/enquiry.dart';
import 'package:hrms_mobile/features/school/presentation/enquiries_screen.dart';

Map<String, dynamic> _row({String status = 'FollowingUp'}) => {
      'id': 1, 'parentName': 'Suresh Kumar', 'relation': 'Father', 'mobile': '+919876543210', 'classWanted': 'LKG', 'forYear': '2027-28',
      'childName': 'Asiya', 'online': false, 'status': status, 'nextDate': status == 'Admitted' ? null : '2026-12-26', 'late': status != 'Admitted',
      'handledByName': 'Asha', 'enquiredOn': '2026-12-20', 'createdByName': 'Office', 'lastNote': 'Will visit', 'whatsAppText': 'Dear Suresh & family',
    };

EnquiryOptions _options({bool branches = false}) => EnquiryOptions.fromJson({
      'me': 2, 'isAdmin': false, 'today': '2026-12-29', 'nextCall': '2026-12-30', 'years': ['2026-27', '2027-28'], 'usualYear': '2027-28',
      'classes': [{'branchId': 1, 'name': 'LKG'}, {'branchId': 2, 'name': 'LKG'}, {'branchId': 2, 'name': '1st'}],
      'branches': branches ? [{'id': 1, 'name': 'North'}, {'id': 2, 'name': 'South'}] : [],
      'sources': ['Walk-in'], 'reasons': ['Too far', 'Other'], 'relations': ['Father', 'Mother', 'Guardian'],
      'people': [{'userId': 2, 'name': 'Asha', 'branchId': 1}, {'userId': 1, 'name': 'Office', 'branchId': null}],
    });

void main() {
  test('call and WhatsApp links', () {
    final e = Enquiry.fromJson(_row());
    expect(e.callUri.toString(), 'tel:+919876543210');
    expect(e.whatsAppUri.toString(), 'https://wa.me/919876543210?text=Dear%20Suresh%20%26%20family');
  });

  test('classes and people of a branch', () {
    expect(_options().classesFor(null), ['LKG', '1st']);
    final o = _options(branches: true);
    expect(o.classesFor(1), ['LKG']);
    expect([for (final p in o.peopleFor(2)) p.name], ['Office']);
  });

  testWidgets('opens on the calls for today; a late one says so', (tester) async {
    final asked = <String>[];
    await tester.pumpWidget(ProviderScope(
      overrides: [
        enquiryOptionsProvider.overrideWith((ref) async => _options()),
        enquiryListProvider.overrideWith((ref, a) async {
          asked.add(a.view);
          return EnquiryList.fromJson({'today': '2026-12-29', 'more': false, 'counts': {'today': 1, 'open': 4}, 'rows': [_row()]});
        }),
      ],
      child: const MaterialApp(home: EnquiriesScreen()),
    ));
    await tester.pumpAndSettle();
    expect(asked, ['today']);
    expect(find.text('Call today (1)'), findsOneWidget);
    expect(find.text('Late: Sat 26 Dec'), findsOneWidget);
    expect(find.byTooltip('WhatsApp'), findsOneWidget);
  });

  Future<void> detail(WidgetTester tester, String status) async {
    await tester.binding.setSurfaceSize(const Size(500, 1400));
    addTearDown(() => tester.binding.setSurfaceSize(null));
    await tester.pumpWidget(ProviderScope(
      overrides: [
        enquiryOptionsProvider.overrideWith((ref) async => _options()),
        enquiryProvider.overrideWith((ref, id) async => EnquiryDetail.fromJson({
              'enquiry': _row(status: status),
              'history': [{'note': 'Will visit', 'status': 'FollowingUp', 'nextDate': '2026-12-26', 'byName': 'Asha', 'at': '2026-12-22 10:15'}],
              'children': [{'id': 5, 'fullName': 'Bilal', 'className': '3rd-A'}],
            })),
      ],
      child: const MaterialApp(home: EnquiryScreen(id: 1)),
    ));
    await tester.pumpAndSettle();
  }

  testWidgets('follow-up needs a line; not joining needs a reason', (tester) async {
    await detail(tester, 'FollowingUp');
    expect(find.text('Bilal, 3rd-A'), findsOneWidget);
    expect(find.text('Next call: Wed 30 Dec'), findsOneWidget);
    await tester.tap(find.text('Save'));
    await tester.pump();
    expect(find.text('Write what was said, in one line.'), findsOneWidget);
    await tester.tap(find.text('Not joining'));
    await tester.pump();
    await tester.tap(find.text('Save'));
    await tester.pump();
    expect(find.text('Choose why they are not joining.'), findsOneWidget);
  });

  testWidgets('an admitted enquiry can only be read', (tester) async {
    await detail(tester, 'Admitted');
    expect(find.text('Save'), findsNothing);
    expect(find.text('Will visit'), findsOneWidget);
  });

  testWidgets('editor: name, mobile, then class', (tester) async {
    await tester.binding.setSurfaceSize(const Size(500, 1600));
    addTearDown(() => tester.binding.setSurfaceSize(null));
    await tester.pumpWidget(ProviderScope(child: MaterialApp(home: EnquiryEditor(options: _options()))));
    Future<void> save(String error) async {
      await tester.tap(find.text('Save'));
      await tester.pump();
      expect(find.text(error), findsOneWidget);
    }

    expect(find.text('Asha (me)'), findsOneWidget);
    await save('Enter the parent\'s name.');
    await tester.enterText(find.widgetWithText(TextField, 'Parent\'s name'), 'Suresh');
    await save('Enter the 10-digit mobile number.');
  });
}
