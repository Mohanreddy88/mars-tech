import 'package:flutter_test/flutter_test.dart';
import 'package:hrms_mobile/core/utils/company_country.dart';
import 'package:hrms_mobile/features/school/data/exams.dart';
import 'package:hrms_mobile/features/school/data/fee_collection.dart';
import 'package:hrms_mobile/features/school/data/price_lists.dart';

void main() {
  test('India payroll uses PF / ESI / Prof. Tax / TDS names', () {
    expect(StatLabels.india.epf, 'PF');
    expect(StatLabels.india.socso, 'ESI');
    expect(StatLabels.india.hasEmployerEis, isFalse);
    expect(StatLabels.malaysia.taxLong, 'Tax (PCB)');
    expect(CompanyCountry.fromJson({'code': 'IN', 'utcOffsetMinutes': 330}).utcOffsetMinutes, 330);
  });

  test('exams/mine gives each class its exams and subjects', () {
    final m = MyExams.fromJson({
      'currentYear': {'id': 1, 'name': '2026-27'},
      'isAdmin': false,
      'classes': [{'id': 5, 'name': 'Class 3', 'children': 30}],
      'exams': [
        {'id': 9, 'name': 'FA-1', 'maxMarks': 20, 'isLocked': false, 'classIds': [5], 'papers': 0},
        {'id': 10, 'name': 'FA-2', 'maxMarks': 20, 'isLocked': true, 'classIds': [6], 'papers': 3},
      ],
      'subjects': [{'classId': 5, 'subjectId': 2, 'name': 'Telugu', 'code': 'TEL'}],
    });
    expect(m.yearName, '2026-27');
    expect(m.examsOf(5).map((e) => e.name), ['FA-1']);
    expect(m.subjectsOf(5).single.code, 'TEL');
  });

  test('a mark row knows when it changed', () {
    final s = MarkSheet.fromJson({
      'exam': {'id': 9, 'name': 'FA-1', 'maxMarks': 20, 'isLocked': false},
      'students': [{'id': 1, 'name': 'Asha', 'roll': 1, 'marks': 18.5, 'absent': false}],
    });
    final r = s.rows.single;
    expect(r.changed, isFalse);
    r.marks = 19;
    expect(r.changed, isTrue);
    expect(marksText(18.5), '18.5');
    expect(marksText(20), '20');
  });

  test('attendance rows: what is saved and what is wrong', () {
    final s = AttendanceSheet.fromJson({
      'exam': {'id': 9, 'isLocked': false},
      'students': [
        {'id': 1, 'name': 'Asha', 'presentDays': 90, 'workingDays': 100},
        {'id': 2, 'name': 'Ravi', 'presentDays': null, 'workingDays': null, 'registerPresentDays': 40, 'registerWorkingDays': 45},
      ],
    });
    final asha = s.rows[0], ravi = s.rows[1];
    expect(asha.changed, isFalse);
    asha.present = 101;
    expect(asha.problem, contains('more than'));
    asha.present = null;
    expect(asha.problem, contains('both'));
    asha.working = null; // both cleared = back to the register
    expect(asha.changed, isTrue);
    expect(asha.problem, isNull);

    expect(ravi.registerWorking, 45);
    ravi.working = 100; // "Fill for all" only: waits for the days present
    expect(ravi.waitingForPresent, isTrue);
    expect(ravi.changed, isFalse);
    expect(ravi.problem, isNull);
    ravi.present = 0;
    expect(ravi.changed, isTrue);
    expect(ravi.problem, isNull);
    ravi.working = 367;
    expect(ravi.problem, contains('366'));
  });

  test('grade of a percentage follows the scale', () {
    final r = ExamResults.fromJson({
      'exam': {'name': 'SA-1', 'isLocked': false},
      'results': [],
      'grades': [
        {'grade': 'B1', 'minPercent': 71},
        {'grade': 'A1', 'minPercent': 91},
        {'grade': 'E', 'minPercent': 0},
      ],
    });
    expect(r.grades.first.grade, 'A1');
    expect(r.gradeOf(95), 'A1');
    expect(r.gradeOf(75), 'B1');
    expect(r.gradeOf(10), 'E');
  });

  test('fee collection: term-wise dues are recognised', () {
    final s = FeeStudent.fromJson({
      'student': {'id': 3, 'fullName': 'Ravi', 'parents': [{'fullName': 'Mohan', 'relationship': 'Father', 'phone': '+919800000000'}]},
      'totals': [{'kind': 'Tuition fee', 'total': 30000, 'paid': 10000, 'balance': 20000}],
      'months': [
        {'id': 11, 'invoiceNo': 'INV-1', 'label': 'Term 2 – Tuition fee', 'kind': 'Tuition fee', 'category': 'Tuition',
         'dueDate': '2026-10-01', 'total': 10000, 'amountPaid': 0, 'balance': 10000, 'isFuture': false, 'isOverdue': true},
      ],
      'advance': 500,
      'receipts': [],
      'today': '2026-12-17',
      'methods': ['Cash', 'UPI'],
    });
    expect(s.termWise, isTrue);
    expect(s.due.single.isOverdue, isTrue);
    expect(s.parents.single.relationship, 'Father');
  });

  test('fee collection: everything paid, and an older server without a status', () {
    final s = FeeStudent.fromJson({
      'student': {'id': 3, 'fullName': 'Ravi'}, 'today': '2026-12-17',
      'status': {'state': 'Paid', 'year': '2026-27', 'billed': 26000, 'paid': 26000, 'next': null,
        'lastReceipt': {'id': 9, 'receiptNo': 'RCT-9', 'familyReceiptNo': null, 'paidOn': '2026-12-15'},
        'invoices': [{'id': 11, 'invoiceNo': 'INV-11', 'label': 'School fees 2026-27', 'total': 26000}]},
    });
    expect(s.status!.state, 'Paid');
    expect(s.status!.lastReceipt!.no, 'RCT-9');
    expect(s.status!.invoices.single.total, 26000);
    expect(FeeStudent.fromJson({'student': {'id': 3}}).status, isNull);
  });

  test('fee collection: only a cheque = no receipt yet, the cheque waits for the bank', () {
    final cheque = {'id': 7, 'slipNo': 'CHQ-202612-0001', 'studentName': 'Ravi', 'paidFor': 'Tuition fee', 'amount': 10000,
      'chequeNo': '123456', 'bankName': 'SBI', 'chequeDate': '2026-12-20', 'receivedOn': '2026-12-17'};
    final r = CollectedReceipt.fromJson({'id': 0, 'receiptNo': 'CHQ-202612-0001', 'amountReceived': 0, 'cheques': [cheque]});
    expect(r.id, 0);
    expect(r.cheques.single.chequeNo, '123456');
    final l = ChequeList.fromJson({'today': '2026-12-17', 'pending': 1, 'pendingAmount': 10000, 'cheques': [cheque]});
    expect(l.pendingAmount, 10000);
    // An older server sends none
    expect(CollectedReceipt.fromJson({'id': 3, 'receiptNo': 'RCT-1'}).cheques, isEmpty);
  });

  test('a deposit whose invoice is unpaid shows "Not paid yet" and cannot be returned', () {
    final d = DepositRec.fromJson({
      'id': 1, 'childName': 'Ravi', 'description': 'Caution deposit', 'amount': 5000,
      'status': 'Held', 'state': 'NotPaid', 'openInvoices': [],
    });
    expect(d.notPaid, isTrue);
    expect(d.held, isFalse);
    expect(d.stateLabel, 'Not paid yet');
    // Older servers send no state: the status is used
    final old = DepositRec.fromJson({'id': 2, 'childName': 'A', 'amount': 100, 'status': 'Held', 'openInvoices': []});
    expect(old.held, isTrue);
  });
}
