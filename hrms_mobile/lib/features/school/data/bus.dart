import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../../core/network/api_client.dart';

int _i(dynamic v) => (v as num?)?.toInt() ?? 0;
String _s(dynamic v) => v as String? ?? '';
List<T> _list<T>(dynamic v, T Function(Map<String, dynamic>) f) =>
    [for (final x in v as List<dynamic>? ?? const []) f(x as Map<String, dynamic>)];

/// One of today's trips of the signed-in driver or attendant (India). Direction: Morning | Evening.
class BusTripRef {
  const BusTripRef({required this.routeId, required this.routeName, required this.direction, required this.children,
      this.busName, this.busNumber, this.on = 0, this.stillOn = 0, this.ended = false});
  final int routeId;
  final String routeName;
  final String? busName;
  final String? busNumber;
  final String direction;
  final int children;
  final int on;
  final int stillOn;
  final bool ended;

  bool get morning => direction == 'Morning';

  factory BusTripRef.fromJson(Map<String, dynamic> j) => BusTripRef(
        routeId: _i(j['routeId']), routeName: _s(j['routeName']), busName: j['busName'] as String?, busNumber: j['busNumber'] as String?,
        direction: _s(j['direction']), children: _i(j['children']), on: _i(j['on']), stillOn: _i(j['stillOn']), ended: j['ended'] as bool? ?? false,
      );
}

class BusContact {
  const BusContact(this.name, this.role, this.phone);
  final String name;

  /// Father, Mother… for a parent; Attendant or Driver for the bus.
  final String role;
  final String? phone;
  Uri get callUri => Uri(scheme: 'tel', path: phone);
}

class BusRider {
  const BusRider({required this.id, required this.fullName, this.className, this.absent = false, this.onAt, this.offAt, this.parents = const []});
  final int id;
  final String fullName;
  final String? className;

  /// A parent reported the absence, or the school marked it.
  final bool absent;

  /// "HH:mm", school time.
  final String? onAt;
  final String? offAt;
  final List<BusContact> parents;

  bool get onBus => onAt != null && offAt == null;

  factory BusRider.fromJson(Map<String, dynamic> j) => BusRider(
        id: _i(j['studentId']), fullName: _s(j['fullName']), className: j['className'] as String?, absent: j['absent'] as bool? ?? false,
        onAt: j['onAt'] as String?, offAt: j['offAt'] as String?,
        parents: _list(j['parents'], (p) => BusContact(_s(p['name']), _s(p['relation']), p['phone'] as String?)),
      );
}

class BusTripStop {
  const BusTripStop(this.name, this.time, this.children);
  final String name;
  final String? time;
  final List<BusRider> children;
  factory BusTripStop.fromJson(Map<String, dynamic> j) =>
      BusTripStop(_s(j['name']), j['time'] as String?, _list(j['children'], BusRider.fromJson));
}

class BusTrip {
  const BusTrip({required this.routeName, required this.direction, required this.stops, this.busName, this.ended = false, this.endedAt});
  final String routeName;
  final String? busName;
  final String direction;
  final bool ended;
  final String? endedAt;
  final List<BusTripStop> stops;

  bool get morning => direction == 'Morning';
  List<BusRider> get riders => [for (final s in stops) ...s.children];
  List<BusRider> get onBus => [for (final r in riders) if (r.onBus) r];

  factory BusTrip.fromJson(Map<String, dynamic> j) => BusTrip(
        routeName: _s(j['routeName']), busName: j['busName'] as String?, direction: _s(j['direction']), ended: j['ended'] as bool? ?? false,
        endedAt: j['endedAt'] as String?, stops: _list(j['stops'], BusTripStop.fromJson),
      );
}

/// One way of a child's bus, for parents and staff.
class ChildBusWay {
  const ChildBusWay({required this.stop, required this.route, this.time, this.busName, this.busNumber, this.onAt, this.offAt, this.people = const []});
  final String stop;
  final String? time;
  final String route;
  final String? busName;
  final String? busNumber;
  final String? onAt;
  final String? offAt;

  /// The attendant first; the driver's number only when the school shows it.
  final List<BusContact> people;

  static ChildBusWay? fromJson(dynamic v) {
    if (v is! Map<String, dynamic>) return null;
    return ChildBusWay(
      stop: _s(v['stop']), time: v['time'] as String?, route: _s(v['route']), busName: v['busName'] as String?, busNumber: v['busNumber'] as String?,
      onAt: v['onAt'] as String?, offAt: v['offAt'] as String?,
      people: _list(v['people'], (p) => BusContact(_s(p['name']), _s(p['role']), p['phone'] as String?)),
    );
  }
}

class ChildBus {
  const ChildBus({this.morning, this.evening, this.attendance = false, this.officePhone});
  final ChildBusWay? morning;
  final ChildBusWay? evening;

  /// Getting on and off is marked, and the parents are told.
  final bool attendance;
  final String? officePhone;
  factory ChildBus.fromJson(Map<String, dynamic> j) => ChildBus(
        morning: ChildBusWay.fromJson(j['morning']), evening: ChildBusWay.fromJson(j['evening']),
        attendance: j['attendance'] as bool? ?? false, officePhone: j['officePhone'] as String?,
      );
}

class BusRepository {
  BusRepository(this._dio);
  final Dio _dio;
  static const _base = 'school/bus';

  Future<List<BusTripRef>> trips() async =>
      _list((await _dio.get<Map<String, dynamic>>('$_base/trips')).data!['trips'], BusTripRef.fromJson);

  Future<BusTrip> trip(int routeId, String direction) async =>
      BusTrip.fromJson((await _dio.get<Map<String, dynamic>>('$_base/trips/$routeId/$direction')).data!);

  /// action: On | Off, or NotOn | NotOff to put a wrong tap right.
  Future<BusTrip> mark(int routeId, String direction, String action, List<int> studentIds) async => BusTrip.fromJson(
      (await _dio.post<Map<String, dynamic>>('$_base/trips/$routeId/$direction/mark', data: {'action': action, 'studentIds': studentIds})).data!);

  /// Empty = ended. Otherwise the children still marked as on the bus: it ends only with [checked].
  Future<List<String>> end(int routeId, String direction, {bool checked = false}) async {
    final r = (await _dio.post<Map<String, dynamic>>('$_base/trips/$routeId/$direction/end', data: {'checked': checked})).data!;
    return r['ended'] == true ? const [] : [for (final n in r['stillOn'] as List<dynamic>? ?? const []) n as String];
  }

  Future<ChildBus> child(int studentId) async => ChildBus.fromJson((await _dio.get<Map<String, dynamic>>('$_base/child/$studentId')).data!);

  /// Which bus each child takes: "Bus 3, JNTU Gate" (class teachers: their own classes).
  Future<Map<int, String>> classBuses() async {
    final rows = (await _dio.get<List<dynamic>>('$_base/children')).data!;
    return {
      for (final x in rows.cast<Map<String, dynamic>>())
        _i(x['studentId']): x['morning'] == x['evening']
            ? _s(x['morning'])
            : [if (x['morning'] != null) 'Morning: ${x['morning']}', if (x['evening'] != null) 'Evening: ${x['evening']}'].join('\n'),
    };
  }
}

final busRepositoryProvider = Provider<BusRepository>((ref) => BusRepository(ref.watch(dioProvider)));
final busTripsProvider = FutureProvider.autoDispose<List<BusTripRef>>((ref) => ref.watch(busRepositoryProvider).trips());
final childBusProvider = FutureProvider.autoDispose.family<ChildBus, int>((ref, id) => ref.watch(busRepositoryProvider).child(id));
final classBusesProvider = FutureProvider.autoDispose<Map<int, String>>((ref) => ref.watch(busRepositoryProvider).classBuses());
