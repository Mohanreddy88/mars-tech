import 'dart:async';

import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../../core/network/api_exception.dart';
import '../../../core/widgets/error_view.dart';
import '../data/library.dart';
import '../data/school_repository.dart';
import 'code_scanner.dart';
import 'homework_widgets.dart' show hwDay;
import 'school_widgets.dart';
import 'setup_widgets.dart';

/// Librarians: give out and take back with the camera, and look up books. Everything else is on the website.
class LibraryScreen extends StatelessWidget {
  const LibraryScreen({super.key});

  @override
  Widget build(BuildContext context) => DefaultTabController(
        length: 2,
        child: Scaffold(
          appBar: AppBar(title: const Text('Library'), bottom: const TabBar(tabs: [Tab(text: 'Give and take back'), Tab(text: 'Books')])),
          body: const TabBarView(children: [_Desk(), _Books()]),
        ),
      );
}

class _Desk extends ConsumerStatefulWidget {
  const _Desk();

  @override
  ConsumerState<_Desk> createState() => _DeskState();
}

class _DeskState extends ConsumerState<_Desk> with AutomaticKeepAliveClientMixin {
  final _who = TextEditingController();
  final _number = TextEditingController();
  Timer? _typing;
  List<LibraryPerson> _hits = const [];
  LibraryPerson? _person;
  LibraryCopy? _copy;

  /// What was done last, and for whom a returned book must be kept.
  String? _done;
  String? _keep;
  bool _busy = false;

  LibraryRepository get _repo => ref.read(libraryRepositoryProvider);

  @override
  bool get wantKeepAlive => true;

  @override
  void dispose() {
    _typing?.cancel();
    _who.dispose();
    _number.dispose();
    super.dispose();
  }

  /// Runs one server call at a time; errors show at the bottom.
  Future<void> _run(Future<void> Function() action) async {
    if (_busy) return;
    setState(() => _busy = true);
    await attempt(context, action);
    if (mounted) setState(() => _busy = false);
  }

  void _setPerson(LibraryPerson p) {
    _person = p;
    _hits = const [];
    _who.clear();
    _done = _keep = null;
  }

  Future<void> _scan(String title, String want) async {
    final code = await ref.read(codeScannerProvider)(context, title);
    if (code != null && mounted) await _find(code, want);
  }

  Future<void> _find(String code, String want) => _run(() async {
        final r = await _repo.scan(code.trim(), want);
        if (!mounted) return;
        setState(() {
          if (r.person != null) _setPerson(r.person!);
          if (r.copy != null) {
            _copy = r.copy;
            _number.clear();
            _done = _keep = null;
          }
        });
      });

  void _search(String text) {
    _typing?.cancel();
    final q = text.trim();
    if (q.length < 2) {
      setState(() => _hits = const []);
      return;
    }
    _typing = Timer(const Duration(milliseconds: 300), () async {
      try {
        final hits = await _repo.people(q);
        if (mounted && q == _who.text.trim()) setState(() => _hits = hits);
      } catch (e) {
        if (mounted) toast(context, ApiException.from(e).message, error: true);
      }
    });
  }

  Future<void> _pick(LibraryPerson p) => _run(() async {
        final full = await _repo.person(p.kind, p.id);
        if (mounted) setState(() => _setPerson(full));
      });

  Future<void> _give({bool confirm = false}) async {
    final c = _copy!, p = _person!;
    String? ask;
    await _run(() async {
      try {
        final after = await _repo.give(c.id, p, confirm: confirm);
        if (!mounted) return;
        setState(() {
          _setPerson(after);
          _copy = null;
          _done = '${c.title} is given to ${p.name}.';
        });
        _refreshBooks();
      } on ConfirmGive catch (e) {
        ask = e.message;
      }
    });
    if (ask == null || !mounted) return;
    final yes = await showDialog<bool>(
      context: context,
      builder: (context) => AlertDialog(
        title: const Text('Give it anyway?'),
        content: Text(ask!),
        actions: [
          TextButton(onPressed: () => Navigator.pop(context, false), child: const Text('Don\'t give')),
          FilledButton(onPressed: () => Navigator.pop(context, true), child: const Text('Give the book')),
        ],
      ),
    );
    if (yes == true && mounted) await _give(confirm: true);
  }

  Future<void> _after(String done, {String? keep}) async {
    final p = _person;
    final fresh = p == null ? null : await _repo.person(p.kind, p.id);
    if (!mounted) return;
    setState(() {
      if (fresh != null) _person = fresh;
      _copy = null;
      _done = done;
      _keep = keep;
    });
    _refreshBooks();
  }

  void _refreshBooks() {
    ref.invalidate(libraryBooksProvider);
    ref.invalidate(libraryCopiesProvider);
  }

  Future<void> _takeBack(LibraryLoan l) => _run(() async {
        final r = await _repo.takeBack(l.id);
        await _after('${r.title} is back from ${r.person}${r.daysLate == 0 ? '' : ', ${r.daysLate == 1 ? '1 day' : '${r.daysLate} days'} late'}.', keep: r.keepFor);
      });

  Future<void> _renew(LibraryLoan l) => _run(() async {
        final n = await _repo.renew(l.id);
        await _after('${n.title} is renewed. Return by ${hwDay(n.dueOn)}.');
      });

  @override
  Widget build(BuildContext context) {
    super.build(context);
    final theme = Theme.of(context);
    final p = _person, c = _copy;
    return ListView(padding: const EdgeInsets.fromLTRB(16, 12, 16, 32), children: [
      if (_busy) const LinearProgressIndicator() else const SizedBox(height: 4),
      const Padding(padding: EdgeInsets.only(bottom: 8), child: SectionTitle('1. Child or staff')),
      if (p == null) ...[
        TextField(
          controller: _who,
          onChanged: _search,
          textInputAction: TextInputAction.search,
          decoration: boxDecoration('Name or number', icon: Icons.person_search_outlined)
              .copyWith(suffixIcon: IconButton(tooltip: 'Scan the ID card', icon: const Icon(Icons.qr_code_scanner), onPressed: _busy ? null : () => _scan('Scan the ID card', 'person'))),
        ),
        for (final h in _hits) ListTile(dense: true, title: Text(h.name), subtitle: Text(h.detail), trailing: const Icon(Icons.chevron_right), onTap: () => _pick(h)),
        Padding(padding: const EdgeInsets.only(top: 6), child: Text('Not needed to take a book back.', style: theme.textTheme.bodySmall)),
      ] else
        Card(
          margin: EdgeInsets.zero,
          child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
            ListTile(
              title: Text(p.name, style: const TextStyle(fontWeight: FontWeight.w700)),
              subtitle: Text('${p.detail}\n${p.loans.length} of ${p.most} books'),
              isThreeLine: true,
              trailing: IconButton(tooltip: 'Next person', icon: const Icon(Icons.close), onPressed: () => setState(() { _person = null; _copy = null; _done = _keep = null; })),
            ),
            for (final l in p.loans) ...[
              const Divider(height: 1),
              Padding(
                padding: const EdgeInsets.fromLTRB(16, 10, 12, 10),
                child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
                  Text(l.title, style: const TextStyle(fontWeight: FontWeight.w600)),
                  Text('No. ${l.accessionNo} · return by ${hwDay(l.dueOn)}', style: theme.textTheme.bodySmall),
                  Wrap(crossAxisAlignment: WrapCrossAlignment.center, spacing: 4, children: [
                    if (l.daysLate > 0) Pill(l.lateText, tone: PillTone.bad),
                    TextButton(onPressed: _busy ? null : () => _takeBack(l), child: const Text('Take back')),
                    TextButton(onPressed: _busy ? null : () => _renew(l), child: const Text('Renew')),
                  ]),
                ]),
              ),
            ],
          ]),
        ),
      const Padding(padding: EdgeInsets.only(top: 10, bottom: 8), child: SectionTitle('2. Book')),
      FilledButton.icon(
        onPressed: _busy ? null : () => _scan('Scan the book', 'book'),
        icon: const Icon(Icons.qr_code_scanner),
        label: const Padding(padding: EdgeInsets.symmetric(vertical: 8), child: Text('Scan the book')),
      ),
      formGap,
      TextField(
        controller: _number,
        textInputAction: TextInputAction.search,
        onSubmitted: (v) { if (v.trim().isNotEmpty) _find(v, 'book'); },
        decoration: boxDecoration('Or type the book number', icon: Icons.tag),
      ),
      formGap,
      if (c != null)
        Card(
          margin: EdgeInsets.zero,
          child: Padding(
            padding: const EdgeInsets.all(16),
            child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
              Text(c.title, style: theme.textTheme.titleMedium?.copyWith(fontWeight: FontWeight.w700)),
              Text([if (c.author != null) c.author!, 'No. ${c.accessionNo}', if (c.shelf != null) 'shelf ${c.shelf}'].join(' · '), style: theme.textTheme.bodySmall),
              const SizedBox(height: 12),
              if (c.loan case final l?) ...[
                Text('With ${l.person}${l.className != null ? ' (${l.className})' : ''}, return by ${hwDay(l.dueOn)}'),
                if (l.daysLate > 0) Align(alignment: Alignment.centerLeft, child: Padding(padding: const EdgeInsets.only(top: 6), child: Pill(l.lateText, tone: PillTone.bad))),
                const SizedBox(height: 12),
                FilledButton(onPressed: _busy ? null : () => _takeBack(l), child: const Text('Take back')),
                OutlinedButton(onPressed: _busy ? null : () => _renew(l), child: const Text('Renew')),
              ] else if (c.status == 'In') ...[
                if (c.waiting.isNotEmpty) Padding(padding: const EdgeInsets.only(bottom: 10), child: Text('Reserved for ${c.waiting.first}', style: TextStyle(color: theme.colorScheme.error))),
                if (p != null)
                  FilledButton(onPressed: _busy ? null : _give, child: Text('Give to ${p.name}, until ${hwDay(p.dueOn)}', textAlign: TextAlign.center))
                else
                  const Text('It is in the library. Choose who takes it.'),
              ] else
                Text('This book is marked ${c.status.toLowerCase()}. Change it on the website if it is back.'),
            ]),
          ),
        )
      else if (_done != null)
        _Note(icon: Icons.check_circle_outline, text: _done!, good: true),
      if (_keep != null) _Note(icon: Icons.bookmark, text: 'Keep it aside for $_keep, who reserved it.', good: false),
    ]);
  }
}

class _Note extends StatelessWidget {
  const _Note({required this.icon, required this.text, required this.good});
  final IconData icon;
  final String text;
  final bool good;

  @override
  Widget build(BuildContext context) => Card(
        margin: const EdgeInsets.only(bottom: 8),
        color: good ? const Color(0xFFDCFCE7) : const Color(0xFFFEF3C7),
        child: ListTile(leading: Icon(icon, color: good ? const Color(0xFF166534) : const Color(0xFF92400E)), title: Text(text, style: const TextStyle(color: Color(0xFF1F2937)))),
      );
}

class _Books extends ConsumerStatefulWidget {
  const _Books();

  @override
  ConsumerState<_Books> createState() => _BooksState();
}

class _BooksState extends ConsumerState<_Books> {
  Timer? _typing;
  String _q = '';

  @override
  void dispose() {
    _typing?.cancel();
    super.dispose();
  }

  void _open(LibraryBook b) => showModalBottomSheet<void>(
        context: context,
        showDragHandle: true,
        isScrollControlled: true,
        useSafeArea: true,
        builder: (_) => _CopiesSheet(book: b),
      );

  @override
  Widget build(BuildContext context) => Column(children: [
        Padding(
          padding: const EdgeInsets.fromLTRB(16, 14, 16, 6),
          child: TextField(
            onChanged: (v) {
              _typing?.cancel();
              _typing = Timer(const Duration(milliseconds: 300), () { if (mounted) setState(() => _q = v.trim()); });
            },
            decoration: boxDecoration('Title, author, subject or number', icon: Icons.search),
          ),
        ),
        Expanded(
          child: ref.watch(libraryBooksProvider(_q)).when(
                loading: () => const Center(child: CircularProgressIndicator()),
                error: (e, _) => ErrorView(error: e, onRetry: () => ref.invalidate(libraryBooksProvider(_q))),
                data: (d) => d.rows.isEmpty
                    ? Center(child: Padding(padding: const EdgeInsets.all(32), child: Text(_q.isEmpty ? 'No books yet. Add them on the website.' : 'No book found', textAlign: TextAlign.center)))
                    : ListView(padding: const EdgeInsets.fromLTRB(12, 4, 12, 24), children: [
                        for (final b in d.rows)
                          Card(
                            child: ListTile(
                              title: Text(b.title, style: const TextStyle(fontWeight: FontWeight.w600)),
                              subtitle: Text([b.author, b.category, if (b.shelf != null) 'shelf ${b.shelf}'].whereType<String>().join(' · ')),
                              trailing: Pill('${b.free} of ${b.copies} in', tone: b.free > 0 ? PillTone.good : PillTone.warn),
                              onTap: () => _open(b),
                            ),
                          ),
                        if (d.total > d.rows.length)
                          Padding(padding: const EdgeInsets.all(12), child: Text('${d.rows.length} of ${d.total} books are shown. Search to find the others.', textAlign: TextAlign.center)),
                      ]),
              ),
        ),
      ]);
}

class _CopiesSheet extends ConsumerWidget {
  const _CopiesSheet({required this.book});
  final LibraryBook book;

  @override
  Widget build(BuildContext context, WidgetRef ref) => ConstrainedBox(
        constraints: BoxConstraints(maxHeight: MediaQuery.sizeOf(context).height * .7),
        child: ListView(shrinkWrap: true, padding: const EdgeInsets.fromLTRB(20, 0, 20, 28), children: [
          Text(book.title, style: Theme.of(context).textTheme.titleLarge),
          if (book.author != null) Text(book.author!),
          const SizedBox(height: 8),
          ...ref.watch(libraryCopiesProvider(book.id)).when(
                loading: () => const [Padding(padding: EdgeInsets.all(24), child: Center(child: CircularProgressIndicator()))],
                error: (e, _) => [ErrorView(error: e, onRetry: () => ref.invalidate(libraryCopiesProvider(book.id)))],
                data: (list) => [
                  for (final c in list)
                    ListTile(
                      contentPadding: EdgeInsets.zero,
                      title: Text('No. ${c.accessionNo}'),
                      subtitle: c.loan == null ? null : Text('${c.loan!.person}${c.loan!.className != null ? ' · ${c.loan!.className}' : ''}, return by ${hwDay(c.loan!.dueOn)}'),
                      trailing: Pill(c.statusText, tone: switch (c.status) { 'In' => PillTone.good, 'Out' => PillTone.info, 'Withdrawn' => PillTone.neutral, _ => PillTone.bad }),
                    ),
                ],
              ),
        ]),
      );
}

// ── Readers ──

/// The books a reader has now and had before.
List<Widget> _readerBooks(BuildContext context, ReaderBooks b, String none) => [
      if (b.now.isEmpty) Padding(padding: const EdgeInsets.symmetric(vertical: 24), child: Text(none, textAlign: TextAlign.center)),
      for (final l in b.now)
        Card(
          child: ListTile(
            contentPadding: const EdgeInsets.symmetric(horizontal: 16, vertical: 6),
            leading: const Icon(Icons.menu_book_outlined, size: 30),
            title: Text(l.title, style: const TextStyle(fontWeight: FontWeight.w700)),
            subtitle: Text('${l.author != null ? '${l.author}\n' : ''}Return by ${hwDay(l.dueOn)}'),
            trailing: l.daysLate > 0 ? Pill(l.lateText, tone: PillTone.bad) : null,
          ),
        ),
      if (b.before.isNotEmpty) ...[
        const Padding(padding: EdgeInsets.only(bottom: 6), child: SectionTitle('Read before')),
        for (final r in b.before)
          ListTile(dense: true, title: Text(r.title), subtitle: Text([if (r.author != null) r.author!, 'returned ${hwDay(r.returnedOn)}'].join(' · '))),
      ],
    ];

/// A parent's child: library books at home, and the return dates.
class ChildLibraryScreen extends ConsumerWidget {
  const ChildLibraryScreen({super.key, required this.childId});
  final int childId;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final children = ref.watch(schoolMeProvider).valueOrNull?.children ?? const [];
    final name = children.where((c) => c.id == childId).map((c) => c.fullName).firstOrNull;
    return Scaffold(
      appBar: AppBar(title: Text(name == null ? 'Library books' : 'Library books · $name')),
      body: ref.watch(childLibraryProvider(childId)).when(
            loading: () => const Center(child: CircularProgressIndicator()),
            error: (e, _) => ErrorView(error: e, onRetry: () => ref.invalidate(childLibraryProvider(childId))),
            data: (b) => RefreshIndicator(
              onRefresh: () => ref.refresh(childLibraryProvider(childId).future),
              child: ListView(
                physics: const AlwaysScrollableScrollPhysics(),
                padding: const EdgeInsets.all(12),
                children: _readerBooks(context, b, 'No library books at home.'),
              ),
            ),
          ),
    );
  }
}

/// Staff: their own books, and for class teachers the books their class has.
class MyLibraryScreen extends ConsumerWidget {
  const MyLibraryScreen({super.key});

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final me = ref.watch(schoolMeProvider).valueOrNull;
    final classes = me != null && me.isTeacher && !me.isAdmin ? me.classes : const [];
    return Scaffold(
      appBar: AppBar(title: const Text('Library books')),
      body: ref.watch(myLibraryProvider).when(
            skipLoadingOnRefresh: true,
            loading: () => const Center(child: CircularProgressIndicator()),
            error: (e, _) => ErrorView(error: e, onRetry: () => ref.invalidate(myLibraryProvider)),
            data: (b) => RefreshIndicator(
              onRefresh: () {
                ref.invalidate(classLibraryProvider);
                return ref.refresh(myLibraryProvider.future);
              },
              child: ListView(physics: const AlwaysScrollableScrollPhysics(), padding: const EdgeInsets.all(12), children: [
                ..._readerBooks(context, b, 'You have no library books.'),
                for (final c in classes) _ClassBooks(classId: c.id, name: c.name),
              ]),
            ),
          ),
    );
  }
}

class _ClassBooks extends ConsumerWidget {
  const _ClassBooks({required this.classId, required this.name});
  final int classId;
  final String name;

  @override
  Widget build(BuildContext context, WidgetRef ref) => Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
        Padding(padding: const EdgeInsets.only(bottom: 6), child: SectionTitle('Class $name')),
        ref.watch(classLibraryProvider(classId)).when(
              skipLoadingOnRefresh: true,
              loading: () => const Padding(padding: EdgeInsets.all(16), child: Center(child: CircularProgressIndicator())),
              error: (e, _) => ErrorView(error: e, onRetry: () => ref.invalidate(classLibraryProvider(classId))),
              data: (rows) {
                final loans = [for (final r in rows) for (final l in r.loans) (r.name, l)];
                if (loans.isEmpty) return const Padding(padding: EdgeInsets.all(12), child: Text('No child has a library book.'));
                return Card(
                  child: Column(children: [
                    for (final (child, l) in loans)
                      ListTile(dense: true, title: Text(child), subtitle: Text('${l.title}\nReturn by ${hwDay(l.dueOn)}'), isThreeLine: true, trailing: l.daysLate > 0 ? Pill(l.lateText, tone: PillTone.bad) : null),
                  ]),
                );
              },
            ),
      ]);
}
