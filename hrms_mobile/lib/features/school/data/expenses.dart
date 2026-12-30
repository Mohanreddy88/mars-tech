import 'dart:typed_data';

import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../../core/network/api_client.dart';
import 'school_repository.dart' show PickedFile;

int _i(dynamic v) => (v as num?)?.toInt() ?? 0;
double _d(dynamic v) => (v as num?)?.toDouble() ?? 0;
String _s(dynamic v) => v as String? ?? '';
List<T> _list<T>(dynamic v, T Function(Map<String, dynamic>) f) =>
    [for (final x in v as List<dynamic>? ?? const []) f(x as Map<String, dynamic>)];

/// How money is paid or returned (India), as the API names them.
const moneyMethods = ['Cash', 'UPI', 'Bank transfer', 'Cheque', 'Card'];

typedef NamedId = ({int id, String name});
NamedId _named(Map<String, dynamic> j) => (id: _i(j['id']), name: _s(j['name']));

/// What the "Add expense" form offers.
class ExpenseOptions {
  const ExpenseOptions({required this.today, required this.isAdmin, required this.types, this.methods = moneyMethods, this.buses = const [], this.branches = const []});
  final String today;

  /// Admins see every expense and the day's money; staff only the expenses they added.
  final bool isAdmin;
  final List<String> methods;

  /// Expense types in use (rent, diesel…).
  final List<NamedId> types;
  final List<({int id, String name, int? branchId})> buses;

  /// Only when the branch has to be chosen: a school group, and no branch picked in the app.
  final List<NamedId> branches;

  factory ExpenseOptions.fromJson(Map<String, dynamic> j) => ExpenseOptions(
        today: _s(j['today']),
        isAdmin: j['isAdmin'] as bool? ?? false,
        methods: [for (final m in j['methods'] as List<dynamic>? ?? moneyMethods) m as String],
        types: [
          for (final t in (j['types'] as List<dynamic>? ?? const []).cast<Map<String, dynamic>>())
            if (t['kind'] == 'Expense' && t['isActive'] == true) _named(t),
        ],
        buses: [
          for (final b in (j['buses'] as List<dynamic>? ?? const []).cast<Map<String, dynamic>>())
            if (b['isActive'] == true) (id: _i(b['id']), name: '${_s(b['name'])} (${_s(b['number'])})', branchId: (b['branchId'] as num?)?.toInt()),
        ],
        branches: _list(j['branches'], _named),
      );
}

class ExpenseRec {
  const ExpenseRec({required this.id, required this.voucherNo, required this.date, required this.type, required this.amount, required this.method,
      this.party, this.reference, this.note, this.busName, this.hasFile = false, this.cancelled = false, this.cancelReason, this.byName = ''});
  final int id;
  final String voucherNo;
  final String date;
  final String type;
  final double amount;
  final String method;
  final String? party;
  final String? reference;
  final String? note;
  final String? busName;
  final bool hasFile;
  final bool cancelled;
  final String? cancelReason;
  final String byName;

  factory ExpenseRec.fromJson(Map<String, dynamic> j) => ExpenseRec(
        id: _i(j['id']), voucherNo: _s(j['voucherNo']), date: _s(j['date']), type: _s(j['type']), amount: _d(j['amount']), method: _s(j['method']),
        party: j['party'] as String?, reference: j['reference'] as String?, note: j['note'] as String?, busName: j['busName'] as String?,
        hasFile: j['hasFile'] as bool? ?? false, cancelled: j['status'] == 'Cancelled', cancelReason: j['cancelReason'] as String?,
        byName: _s(j['createdByName']),
      );
}

class ExpenseList {
  const ExpenseList({required this.total, required this.count, required this.rows});

  /// Without the cancelled ones.
  final double total;
  final int count;

  /// The newest ones (the server sends a limited number).
  final List<ExpenseRec> rows;

  factory ExpenseList.fromJson(Map<String, dynamic> j) =>
      ExpenseList(total: _d(j['total']), count: _i(j['count']), rows: _list(j['rows'], ExpenseRec.fromJson));
}

/// One line of the day book.
class MoneyLine {
  const MoneyLine({required this.title, required this.method, required this.amount, required this.isIn, this.refNo});
  final String title;
  final String method;
  final double amount;
  final bool isIn;
  final String? refNo;

  factory MoneyLine.fromJson(Map<String, dynamic> j) =>
      MoneyLine(title: _s(j['title']), method: _s(j['method']), amount: _d(j['amount']), isIn: j['isIn'] as bool? ?? false, refNo: j['refNo'] as String?);
}

/// Today's money (admins): the cash box, and all money in and out.
class DayMoney {
  const DayMoney({required this.started, this.branchId, this.branches = const [], this.date = '', this.opening = 0, this.cashIn = 0, this.cashOut = 0,
      this.cash = 0, this.moneyIn = 0, this.moneyOut = 0, this.closed = false, this.linesIn = const [], this.linesOut = const [], this.moves = const [],
      this.chequeCount = 0, this.chequeTotal = 0});

  /// The school has chosen its first day and opening cash (on the website).
  final bool started;
  final int? branchId;
  final List<NamedId> branches;
  final String date;
  final double opening;
  final double cashIn;
  final double cashOut;
  final double cash;
  final double moneyIn;
  final double moneyOut;
  final bool closed;
  final List<MoneyLine> linesIn;
  final List<MoneyLine> linesOut;

  /// Cash to and from the bank: neither earned nor spent.
  final List<MoneyLine> moves;
  final int chequeCount;
  final double chequeTotal;

  factory DayMoney.fromJson(Map<String, dynamic> j) {
    final cheques = j['chequesWaiting'] as Map<String, dynamic>? ?? const {};
    return DayMoney(
      started: j['started'] as bool? ?? false, branchId: (j['branchId'] as num?)?.toInt(), branches: _list(j['branches'], _named), date: _s(j['date']),
      opening: _d(j['opening']), cashIn: _d(j['cashIn']), cashOut: _d(j['cashOut']), cash: _d(j['cash']), moneyIn: _d(j['moneyIn']), moneyOut: _d(j['moneyOut']),
      closed: j['closing'] != null, linesIn: _list(j['linesIn'], MoneyLine.fromJson), linesOut: _list(j['linesOut'], MoneyLine.fromJson),
      moves: _list(j['moves'], MoneyLine.fromJson), chequeCount: _i(cheques['count']), chequeTotal: _d(cheques['total']),
    );
  }
}

/// Expenses and today's money (India). Closing the day, reports and corrections are on the website.
class ExpensesRepository {
  ExpensesRepository(this._dio);
  final Dio _dio;
  static const _base = 'school/expenses';

  Future<ExpenseOptions> options() async => ExpenseOptions.fromJson((await _dio.get<Map<String, dynamic>>('$_base/options')).data ?? const {});

  /// Newest first.
  Future<ExpenseList> list({required String from, required String to}) async {
    final r = await _dio.get<Map<String, dynamic>>(_base, queryParameters: {'kind': 'Expense', 'from': from, 'to': to});
    return ExpenseList.fromJson(r.data ?? const {});
  }

  Future<ExpenseRec> add({int? branchId, required String date, required int typeId, required double amount, required String party, required String method,
      String? reference, String? note, int? busId}) async {
    final r = await _dio.post<Map<String, dynamic>>(_base, data: {
      'kind': 'Expense', 'branchId': branchId, 'date': date, 'typeId': typeId, 'amount': amount, 'party': party, 'method': method,
      'reference': reference, 'note': note, 'busId': busId,
    });
    return ExpenseRec.fromJson(r.data ?? const {});
  }

  /// Attaches the bill, or puts another in its place.
  Future<void> addBill(int id, PickedFile file) => _dio.post<dynamic>('$_base/$id/file',
      data: FormData.fromMap({'file': MultipartFile.fromBytes(file.bytes, filename: file.name)}),
      options: Options(sendTimeout: const Duration(minutes: 5), receiveTimeout: const Duration(minutes: 2)));

  /// [what]: 'file' (the bill) or 'voucher' (PDF).
  Future<Uint8List> download(int id, String what) async {
    final r = await _dio.get<List<int>>('$_base/$id/$what', options: Options(responseType: ResponseType.bytes, receiveTimeout: const Duration(minutes: 5)));
    return Uint8List.fromList(r.data ?? const []);
  }

  /// Today's money. [branchId]: whose cash box, for a school group.
  Future<DayMoney> today(int? branchId) async {
    final r = await _dio.get<Map<String, dynamic>>('school/day-book', queryParameters: {if (branchId != null) 'branchId': branchId});
    return DayMoney.fromJson(r.data ?? const {});
  }
}

final expensesRepositoryProvider = Provider<ExpensesRepository>((ref) => ExpensesRepository(ref.watch(dioProvider)));
final expenseOptionsProvider = FutureProvider.autoDispose<ExpenseOptions>((ref) => ref.watch(expensesRepositoryProvider).options());
final expenseListProvider = FutureProvider.autoDispose.family<ExpenseList, ({String from, String to})>(
    (ref, days) => ref.watch(expensesRepositoryProvider).list(from: days.from, to: days.to));
final dayMoneyProvider = FutureProvider.autoDispose.family<DayMoney, int?>((ref, branchId) => ref.watch(expensesRepositoryProvider).today(branchId));
