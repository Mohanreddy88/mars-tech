import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_secure_storage/flutter_secure_storage.dart';

import '../../features/auth/application/auth_controller.dart';
import '../network/api_client.dart';

/// School groups with several branches at one web address (Master → Branches on the web).
/// The head office picks a branch (or all branches); a branch admin always works in their own.
/// The server decides what each request may see — the choice only narrows it.
class BranchChoice {
  BranchChoice._();

  static const _key = 'hrms_branch';
  static const _storage = FlutterSecureStorage(aOptions: AndroidOptions(encryptedSharedPreferences: true));

  /// The branch picked (null = all branches), sent with every request as X-Branch-Id.
  static int? id;

  static Future<void> load() async {
    try {
      id = int.tryParse(await _storage.read(key: _key) ?? '');
    } catch (_) {
      id = null;
    }
  }

  static Future<void> save(int? branchId) async {
    id = branchId;
    try {
      if (branchId == null) {
        await _storage.delete(key: _key);
      } else {
        await _storage.write(key: _key, value: '$branchId');
      }
    } catch (_) {/* storage unavailable: kept for this session */}
  }
}

class BranchItem {
  const BranchItem(this.id, this.name, this.isActive);
  final int id;
  final String name;
  final bool isActive;
}

/// GET /api/branches: the branches this admin may pick and whether they are a branch admin.
class BranchInfo {
  const BranchInfo({required this.isBranchAdmin, required this.currentBranchId, required this.branches});
  final bool isBranchAdmin;
  final int? currentBranchId;
  final List<BranchItem> branches;

  bool get hasBranches => branches.isNotEmpty;
  List<BranchItem> get active => branches.where((b) => b.isActive).toList();
  String? get currentName {
    for (final b in branches) {
      if (b.id == currentBranchId) return b.name;
    }
    return null;
  }

  factory BranchInfo.fromJson(Map<String, dynamic> j) => BranchInfo(
        isBranchAdmin: j['isBranchAdmin'] as bool? ?? false,
        currentBranchId: j['currentBranchId'] as int?,
        branches: ((j['branches'] as List?) ?? const [])
            .map((e) => (e as Map).cast<String, dynamic>())
            .map((b) => BranchItem(b['id'] as int, b['name'] as String? ?? '', b['isActive'] as bool? ?? true))
            .toList(),
      );
}

/// Admins only; null for other logins, companies without branches' errors, or an older server.
final branchInfoProvider = FutureProvider<BranchInfo?>((ref) async {
  final session = ref.watch(authControllerProvider);
  if (session == null || session.role != 'Admin') return null;
  try {
    final r = await ref.watch(dioProvider).get<Map<String, dynamic>>('branches');
    final info = r.data == null ? null : BranchInfo.fromJson(r.data!);
    // A picked branch that was deleted or switched off: back to all branches
    if (info != null && !info.isBranchAdmin && BranchChoice.id != null &&
        !info.active.any((b) => b.id == BranchChoice.id)) {
      await BranchChoice.save(null);
    }
    return info;
  } catch (_) {
    return null;
  }
});

/// This login is a branch admin: no HR / payroll / settings screens (the server refuses them).
final isBranchAdminProvider = Provider<bool>((ref) => ref.watch(branchInfoProvider).valueOrNull?.isBranchAdmin ?? false);

/// Pick a branch (null = all branches): every screen reloads for it (all data comes through dioProvider).
Future<void> pickBranch(WidgetRef ref, int? branchId) async {
  await BranchChoice.save(branchId);
  ref.invalidate(dioProvider);
}
