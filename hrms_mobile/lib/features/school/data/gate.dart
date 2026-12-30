import 'dart:convert';
import 'dart:math';
import 'dart:typed_data';

import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../../core/network/api_client.dart';

int _i(dynamic v) => (v as num?)?.toInt() ?? 0;
int? _n(dynamic v) => (v as num?)?.toInt();
String _s(dynamic v) => v as String? ?? '';
bool _b(dynamic v) => v as bool? ?? false;
List<T> _list<T>(dynamic v, T Function(Map<String, dynamic>) f) =>
    [for (final x in v as List<dynamic>? ?? const []) f(x as Map<String, dynamic>)];

class GateVisit {
  const GateVisit({
    required this.id, required this.passNo, required this.date, required this.status, required this.name, required this.phone, required this.purpose, required this.host,
    this.from, this.child, this.people = 1, this.vehicleNo, this.cardNo, this.note, this.hasPhoto = false, this.expectedAt, this.answer, this.answeredBy, this.arrivedAt, this.inAt, this.outAt,
  });
  final int id;
  final String passNo;
  final String date;

  /// Expected, Waiting, Wait, Approved, Refused, Blocked, Inside, Left or Cancelled.
  final String status;
  final String name;
  final String phone;
  final String purpose;

  /// "Office" when nobody in particular is visited.
  final String host;
  final String? from;
  final String? child;
  final int people;
  final String? vehicleNo;
  final String? cardNo;
  final String? note;
  final bool hasPhoto;
  final String? expectedAt;
  final String? answer;
  final String? answeredBy;
  final String? arrivedAt;
  final String? inAt;
  final String? outAt;

  factory GateVisit.fromJson(Map<String, dynamic> j) => GateVisit(
        id: _i(j['id']), passNo: _s(j['passNo']), date: _s(j['date']), status: _s(j['status']), name: _s(j['name']), phone: _s(j['phone']), purpose: _s(j['purpose']), host: _s(j['host']),
        from: j['from'] as String?, child: j['child'] as String?, people: _n(j['people']) ?? 1, vehicleNo: j['vehicleNo'] as String?, cardNo: j['cardNo'] as String?, note: j['note'] as String?,
        hasPhoto: _b(j['hasPhoto']), expectedAt: j['expectedAt'] as String?, answer: j['answer'] as String?, answeredBy: j['answeredBy'] as String?, arrivedAt: j['arrivedAt'] as String?,
        inAt: j['inAt'] as String?, outAt: j['outAt'] as String?,
      );
}

/// A child leaving early, or a staff member going out.
class GatePass {
  const GatePass({
    required this.id, required this.passNo, required this.date, required this.kind, required this.status, required this.person, required this.reason, this.studentId, this.className,
    this.collector, this.collectorPhone, this.collectorAs, this.allowedBy, this.willReturn = false, this.returnBy, this.outAt, this.backAt, this.byId = 0,
  });
  final int id;
  final String passNo;
  final String date;

  /// Child or Staff.
  final String kind;

  /// Pending, Approved, Refused, Out, Back or Cancelled.
  final String status;
  final int? studentId;
  final String person;
  final String? className;
  final String reason;
  final String? collector;
  final String? collectorPhone;
  final String? collectorAs;
  final String? allowedBy;
  final bool willReturn;
  final String? returnBy;
  final String? outAt;
  final String? backAt;

  /// The login that made it.
  final int byId;

  bool get isOpen => status == 'Pending' || status == 'Approved';

  factory GatePass.fromJson(Map<String, dynamic> j) => GatePass(
        id: _i(j['id']), passNo: _s(j['passNo']), date: _s(j['date']), kind: _s(j['kind']), status: _s(j['status']), studentId: _n(j['studentId']), person: _s(j['person']), className: j['className'] as String?,
        reason: _s(j['reason']), collector: j['collector'] as String?, collectorPhone: j['collectorPhone'] as String?, collectorAs: j['collectorAs'] as String?, allowedBy: j['allowedBy'] as String?,
        willReturn: _b(j['willReturn']), returnBy: j['returnBy'] as String?, outAt: j['outAt'] as String?, backAt: j['backAt'] as String?, byId: _i(j['byId']),
      );
}

typedef GateHost = ({int id, String name, String detail, int? branchId});
typedef GateBranch = ({int id, String name});
typedef GateChild = ({int id, String name, String detail});

/// Someone the school knows for a child: a parent, an approved pick-up person or the person on today's note.
typedef Collector = ({String key, String name, String as, String? phone});

List<GateBranch> _branches(dynamic v) => _list(v, (j) => (id: _i(j['id']), name: _s(j['name'])));
List<String> _purposes(dynamic v) => [for (final p in v as List<dynamic>? ?? const []) p as String];

class GateOverview {
  const GateOverview({
    required this.today, this.isAdmin = false, this.approval = false, this.photoRequired = false, this.purposes = const [], this.hosts = const [], this.branches = const [],
    this.atGate = const [], this.inside = const [], this.expected = const [], this.passes = const [], this.outNow = const [],
  });
  final String today;
  final bool isAdmin;

  /// The person visited is asked first.
  final bool approval;
  final bool photoRequired;
  final List<String> purposes;
  final List<GateHost> hosts;
  final List<GateBranch> branches;
  final List<GateVisit> atGate;
  final List<GateVisit> inside;
  final List<GateVisit> expected;

  /// Children whose pass is open.
  final List<GatePass> passes;

  /// People who come back today.
  final List<GatePass> outNow;

  factory GateOverview.fromJson(Map<String, dynamic> j) => GateOverview(
        today: _s(j['today']), isAdmin: _b(j['isAdmin']), approval: _b(j['approval']), photoRequired: _b(j['photoRequired']), purposes: _purposes(j['purposes']),
        hosts: _list(j['hosts'], (h) => (id: _i(h['id']), name: _s(h['name']), detail: _s(h['detail']), branchId: _n(h['branchId']))), branches: _branches(j['branches']),
        atGate: _list(j['atGate'], GateVisit.fromJson), inside: _list(j['inside'], GateVisit.fromJson), expected: _list(j['expected'], GateVisit.fromJson),
        passes: _list(j['passes'], GatePass.fromJson), outNow: _list(j['outNow'], GatePass.fromJson),
      );
}

/// What the school knows about a mobile number.
class GatePerson {
  const GatePerson({this.name, this.isParent = false, this.children = const [], this.from, this.vehicleNo, this.lastVisit, this.inside = false, this.expected, this.blocked});
  final String? name;
  final bool isParent;
  final List<GateChild> children;
  final String? from;
  final String? vehicleNo;
  final String? lastVisit;
  final bool inside;
  final GateVisit? expected;

  /// Why the person is blocked.
  final String? blocked;

  factory GatePerson.fromJson(Map<String, dynamic> j) => GatePerson(
        name: j['name'] as String?, isParent: _b(j['isParent']), children: _list(j['children'], (c) => (id: _i(c['id']), name: _s(c['name']), detail: _s(c['className']))),
        from: j['from'] as String?, vehicleNo: j['vehicleNo'] as String?, lastVisit: j['lastVisit'] as String?, inside: _b(j['inside']),
        expected: j['expected'] == null ? null : GateVisit.fromJson(j['expected'] as Map<String, dynamic>), blocked: j['blocked'] as String?,
      );
}

/// A staff member's own visitors.
class GateMine {
  const GateMine({required this.today, this.linked = true, this.purposes = const [], this.passes = false, this.branches = const [], this.now = const [], this.expected = const [], this.before = const []});
  final String today;

  /// The login belongs to a staff record.
  final bool linked;
  final List<String> purposes;

  /// May make gate passes (class teachers, the office).
  final bool passes;
  final List<GateBranch> branches;
  final List<GateVisit> now;
  final List<GateVisit> expected;
  final List<GateVisit> before;

  factory GateMine.fromJson(Map<String, dynamic> j) => GateMine(
        today: _s(j['today']), linked: _b(j['linked']), purposes: _purposes(j['purposes']), passes: _b(j['passes']), branches: _branches(j['branches']),
        now: _list(j['now'], GateVisit.fromJson), expected: _list(j['expected'], GateVisit.fromJson), before: _list(j['before'], GateVisit.fromJson),
      );
}

/// The same for one form until it is saved, so pressing twice saves once.
String gateKey() => '${DateTime.now().millisecondsSinceEpoch.toRadixString(36)}-${Random().nextInt(1 << 31).toRadixString(36)}';

/// Visitors & Gate (India). Blocked people, reports, settings and printing for the counter are on the website.
class GateRepository {
  GateRepository(this._dio);
  final Dio _dio;
  static const _base = 'school/gate';

  Future<Map<String, dynamic>> _get(String path, [Map<String, dynamic>? q]) async => (await _dio.get<Map<String, dynamic>>('$_base/$path', queryParameters: q)).data ?? const {};
  Future<Map<String, dynamic>> _post(String path, [Map<String, dynamic> data = const {}]) async => (await _dio.post<Map<String, dynamic>>('$_base/$path', data: data)).data ?? const {};
  static String? _photo(Uint8List? p) => p == null ? null : 'data:image/jpeg;base64,${base64Encode(p)}';

  Future<GateOverview> overview() async => GateOverview.fromJson(await _get('overview'));
  Future<GatePerson> person(String phone) async => GatePerson.fromJson(await _get('person', {'phone': phone}));

  /// A scanned pass or ID card, or a typed pass number.
  Future<({GateVisit? visit, GatePass? pass})> scan(String code) async {
    final j = await _get('scan', {'code': code});
    return (
      visit: j['visit'] == null ? null : GateVisit.fromJson(j['visit'] as Map<String, dynamic>),
      pass: j['pass'] == null ? null : GatePass.fromJson(j['pass'] as Map<String, dynamic>),
    );
  }

  Future<GateVisit> arrive(Map<String, dynamic> v, Uint8List? photo) async => GateVisit.fromJson(await _post('visits', {...v, 'photo': _photo(photo)}));
  Future<GateVisit> letIn(int id, [Map<String, dynamic> v = const {}, Uint8List? photo]) async => GateVisit.fromJson(await _post('visits/$id/let-in', {...v, 'photo': _photo(photo)}));
  Future<void> left(int id) => _post('visits/$id/left');

  /// Went away without coming in.
  Future<void> close(int id) => _post('visits/$id/close');
  Future<Uint8List> photo(int id) async =>
      Uint8List.fromList((await _dio.get<List<int>>('$_base/visits/$id/photo', options: Options(responseType: ResponseType.bytes))).data ?? const []);

  Future<GateMine> mine() async => GateMine.fromJson(await _get('mine'));

  /// [answer] in, wait or no.
  Future<void> answer(int id, String answer, String? note) => _post('visits/$id/answer', {'answer': answer, 'note': note});
  Future<GateVisit> announce(Map<String, dynamic> v) async => GateVisit.fromJson(await _post('expected', v));
  Future<void> cancelExpected(int id) => _post('expected/$id/cancel');

  /// Today's passes: a class teacher gets the children of their classes.
  Future<List<GatePass>> passes() async => _list((await _dio.get<List<dynamic>>('$_base/passes')).data, GatePass.fromJson);
  Future<List<GateChild>> children(String q) async =>
      _list((await _dio.get<List<dynamic>>('$_base/children', queryParameters: {'q': q})).data, (j) => (id: _i(j['id']), name: _s(j['name']), detail: _s(j['detail'])));
  Future<List<Collector>> collectors(int studentId) async => _list((await _dio.get<List<dynamic>>('$_base/collectors/$studentId')).data,
      (j) => (key: _s(j['key']), name: _s(j['name']), as: _s(j['as']), phone: j['phone'] as String?));

  /// [kind] Child or Staff.
  Future<GatePass> makePass(String kind, Map<String, dynamic> p) async => GatePass.fromJson(await _post('passes/${kind.toLowerCase()}', p));
  Future<void> decide(int id, bool allow, String? note) => _post('passes/$id/decide', {'allow': allow, 'note': note});
  Future<void> out(int id, String? collector) => _post('passes/$id/out', {'collector': collector});
  Future<void> back(int id) => _post('passes/$id/back');
  Future<void> cancelPass(int id) => _post('passes/$id/cancel');

  /// Times a parent's own child left early.
  Future<List<GatePass>> child(int studentId) async => _list((await _dio.get<List<dynamic>>('$_base/child/$studentId')).data, GatePass.fromJson);
}

final gateRepositoryProvider = Provider<GateRepository>((ref) => GateRepository(ref.watch(dioProvider)));
final gateOverviewProvider = FutureProvider.autoDispose<GateOverview>((ref) => ref.watch(gateRepositoryProvider).overview());
final gateMineProvider = FutureProvider.autoDispose<GateMine>((ref) => ref.watch(gateRepositoryProvider).mine());
final gatePassesProvider = FutureProvider.autoDispose<List<GatePass>>((ref) => ref.watch(gateRepositoryProvider).passes());
final gatePhotoProvider = FutureProvider.autoDispose.family<Uint8List, int>((ref, id) => ref.watch(gateRepositoryProvider).photo(id));
final childGateProvider = FutureProvider.autoDispose.family<List<GatePass>, int>((ref, id) => ref.watch(gateRepositoryProvider).child(id));
