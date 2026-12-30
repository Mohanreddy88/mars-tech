import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../../core/network/api_exception.dart';
import '../../../core/widgets/error_view.dart';
import '../data/homework.dart';
import '../data/school_models.dart';
import '../data/school_repository.dart';
import 'homework_widgets.dart';
import 'school_widgets.dart';

/// Staff: one day's homework by class, which classes have none, and add / edit / delete.
class HomeworkScreen extends ConsumerStatefulWidget {
  const HomeworkScreen({super.key});

  @override
  ConsumerState<HomeworkScreen> createState() => _HomeworkScreenState();
}

class _HomeworkScreenState extends ConsumerState<HomeworkScreen> {
  String? _date; // null = today

  Future<void> _edit(HomeworkDay day, {int? classId, HomeworkItem? item}) async {
    final saved = await Navigator.of(context).push<bool>(MaterialPageRoute(
        fullscreenDialog: true, builder: (_) => HomeworkEditor(day: day, classId: classId, item: item)));
    if (saved == true) ref.invalidate(homeworkDayProvider);
  }

  Future<void> _delete(HomeworkItem h, String className) async {
    final ok = await showDialog<bool>(
      context: context,
      builder: (ctx) => AlertDialog(
        title: const Text('Delete homework'),
        content: Text('Delete the ${h.subject} homework of $className? Parents will no longer see it.'),
        actions: [
          TextButton(onPressed: () => Navigator.pop(ctx, false), child: const Text('Cancel')),
          FilledButton(onPressed: () => Navigator.pop(ctx, true), child: const Text('Delete')),
        ],
      ),
    );
    if (ok != true || !mounted) return;
    if (await attempt(context, () => ref.read(homeworkRepositoryProvider).remove(h.id), done: 'Homework deleted')) {
      ref.invalidate(homeworkDayProvider);
    }
  }

  @override
  Widget build(BuildContext context) {
    final state = ref.watch(homeworkDayProvider(_date));
    final day = state.valueOrNull;
    final theme = Theme.of(context);
    final muted = theme.textTheme.bodySmall?.copyWith(color: theme.colorScheme.onSurfaceVariant);
    final date = _date ?? day?.date ?? schoolToday();

    return Scaffold(
      appBar: AppBar(title: const Text('Homework')),
      floatingActionButton: day != null && day.canAdd
          ? FloatingActionButton.extended(onPressed: () => _edit(day), icon: const Icon(Icons.add), label: const Text('Add homework'))
          : null,
      body: Column(children: [
        Row(children: [
          IconButton(onPressed: () => setState(() => _date = addDays(date, -1)), icon: const Icon(Icons.chevron_left), tooltip: 'Previous day'),
          Expanded(
            child: TextButton(
              onPressed: () async {
                final today = ymdToDate(schoolToday());
                final picked = await showDatePicker(
                  context: context,
                  initialDate: ymdToDate(date),
                  firstDate: today.subtract(const Duration(days: 730)),
                  lastDate: today.add(const Duration(days: 30)),
                );
                if (picked != null) setState(() => _date = dateToYmd(picked));
              },
              child: Text('${date == schoolToday() ? 'Today, ' : ''}${hwDay(date)}', style: theme.textTheme.titleMedium),
            ),
          ),
          IconButton(
            onPressed: date.compareTo(addDays(schoolToday(), 30)) >= 0 ? null : () => setState(() => _date = addDays(date, 1)),
            icon: const Icon(Icons.chevron_right),
            tooltip: 'Next day',
          ),
        ]),
        Expanded(
          child: state.when(
            skipLoadingOnRefresh: true,
            loading: () => const Center(child: CircularProgressIndicator()),
            error: (e, _) => ErrorView(error: e, onRetry: () => ref.invalidate(homeworkDayProvider(_date))),
            data: (d) {
              final given = [for (final c in d.classes) if (c.rows.isNotEmpty) c];
              return RefreshIndicator(
                onRefresh: () => ref.refresh(homeworkDayProvider(_date).future),
                child: ListView(
                  physics: const AlwaysScrollableScrollPhysics(),
                  padding: const EdgeInsets.fromLTRB(12, 0, 12, 96),
                  children: [
                    if (d.date.compareTo(d.today) >= 0)
                      Padding(
                        padding: const EdgeInsets.all(8),
                        child: Text(
                          d.date == d.today
                              ? 'Parents get one notice per class at ${clock12(d.noticeAt)}. Homework added after that is sent within a few minutes.'
                              : 'Parents see this homework from ${hwDay(d.date)} and are told at ${clock12(d.noticeAt)} that day.',
                          style: muted,
                        ),
                      ),
                    if (d.without.isNotEmpty)
                      Card(
                        color: const Color(0xFFFFFBEB),
                        child: Padding(
                          padding: const EdgeInsets.all(12),
                          child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
                            Text('No homework ${d.date == d.today ? 'today' : 'on ${hwDay(d.date)}'} (${d.without.length})',
                                style: const TextStyle(color: Color(0xFF92400E), fontWeight: FontWeight.w700)),
                            const SizedBox(height: 4),
                            Wrap(spacing: 8, children: [
                              for (final c in d.without)
                                d.canAdd ? ActionChip(label: Text(c.name), onPressed: () => _edit(d, classId: c.id)) : Chip(label: Text(c.name)),
                            ]),
                          ]),
                        ),
                      ),
                    if (given.isEmpty && d.without.isEmpty)
                      Padding(
                        padding: const EdgeInsets.symmetric(vertical: 60, horizontal: 24),
                        child: Text(d.isSchoolDay ? 'No homework on this day.' : 'This is a holiday. No homework.', textAlign: TextAlign.center),
                      ),
                    for (final c in given) ...[
                      Padding(
                        padding: const EdgeInsets.fromLTRB(8, 12, 8, 4),
                        child: Text(c.name, style: theme.textTheme.titleMedium?.copyWith(fontWeight: FontWeight.w700)),
                      ),
                      for (final h in c.rows)
                        Card(
                          margin: const EdgeInsets.only(bottom: 8),
                          child: Padding(
                            padding: const EdgeInsets.fromLTRB(16, 8, 4, 12),
                            child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
                              Row(children: [
                                Expanded(child: Text(h.subject, style: theme.textTheme.titleSmall?.copyWith(fontWeight: FontWeight.w700))),
                                Pill('Due ${hwDay(h.dueDate)}'),
                                if (h.canEdit)
                                  PopupMenuButton<String>(
                                    onSelected: (v) => v == 'edit' ? _edit(d, item: h) : _delete(h, c.name),
                                    itemBuilder: (_) => const [
                                      PopupMenuItem(value: 'edit', child: Text('Edit')),
                                      PopupMenuItem(value: 'delete', child: Text('Delete')),
                                    ],
                                  )
                                else
                                  const SizedBox(width: 12, height: 40),
                              ]),
                              Text(h.text),
                              if (h.files.isNotEmpty) Padding(padding: const EdgeInsets.only(top: 6), child: HomeworkFiles(files: h.files)),
                              const SizedBox(height: 6),
                              Text('${h.by}${h.told ? ' · Parents told' : ''}', style: muted),
                            ]),
                          ),
                        ),
                    ],
                  ],
                ),
              );
            },
          ),
        ),
      ]),
    );
  }
}

/// Add homework (one or several classes) or change one class's homework.
class HomeworkEditor extends ConsumerStatefulWidget {
  const HomeworkEditor({super.key, required this.day, this.classId, this.item});
  final HomeworkDay day;
  final int? classId;
  final HomeworkItem? item;

  @override
  ConsumerState<HomeworkEditor> createState() => _HomeworkEditorState();
}

class _HomeworkEditorState extends ConsumerState<HomeworkEditor> {
  static const _other = '\u0000other';
  static const _maxFiles = 5;

  final _classIds = <int>{};
  final _typed = TextEditingController();
  final _text = TextEditingController();
  String? _subject;
  late String _due;
  late final List<HomeworkFile> _kept = [...?widget.item?.files];
  final _removed = <int>[];
  final _photos = <PickedFile>[];
  List<int>? _savedIds; // saved already; a photo is tried again
  bool _saving = false;
  String? _error;

  List<HomeworkClass> get _chosen => [for (final c in widget.day.classes) if (_classIds.contains(c.id)) c];
  bool get _canType => _chosen.every((c) => c.anySubject);

  @override
  void initState() {
    super.initState();
    final item = widget.item;
    final only = widget.day.classes.length == 1 ? widget.day.classes.first.id : null;
    final first = item?.classId ?? widget.classId ?? only;
    if (first != null) _classIds.add(first);
    _due = item?.dueDate ?? widget.day.nextSchoolDay;
    if (item != null) {
      _text.text = item.text;
      if (homeworkSubjects(_chosen).contains(item.subject)) {
        _subject = item.subject;
      } else if (_canType) {
        _subject = _other;
        _typed.text = item.subject;
      }
    }
    _fixSubject();
  }

  @override
  void dispose() {
    _typed.dispose();
    _text.dispose();
    super.dispose();
  }

  /// Keeps the subject valid for the classes chosen; typed straight away when there is no list.
  void _fixSubject() {
    final list = homeworkSubjects(_chosen);
    if (_subject != null && (_subject == _other ? !_canType : !list.contains(_subject))) _subject = null;
    if (_subject == null && _classIds.isNotEmpty) {
      if (list.isEmpty && _canType) _subject = _other;
      if (list.length == 1 && !_canType) _subject = list.first;
    }
  }

  Future<void> _save() async {
    final subject = (_subject == _other ? _typed.text : _subject ?? '').trim();
    final text = _text.text.trim();
    final problem = _classIds.isEmpty
        ? 'Choose a class.'
        : subject.isEmpty
            ? 'Choose the subject.'
            : text.isEmpty
                ? 'Write the homework.'
                : null;
    setState(() => _error = problem);
    if (problem != null) return;
    setState(() => _saving = true);
    final repo = ref.read(homeworkRepositoryProvider);
    try {
      final ids = _savedIds ?? (widget.item == null ? null : [widget.item!.id]);
      if (ids == null) {
        _savedIds = await repo.create(classIds: _classIds.toList(), date: widget.day.date, subject: subject, text: text, dueDate: _due);
      } else {
        for (final id in ids) {
          await repo.update(id, subject: subject, text: text, dueDate: _due);
        }
        _savedIds = ids;
      }
      while (_removed.isNotEmpty) {
        await repo.removeFile(_removed.first);
        _removed.removeAt(0);
      }
      while (_photos.isNotEmpty) {
        try {
          await repo.addPhoto(_savedIds!, _photos.first);
        } catch (e) {
          throw ApiException('The homework is saved, but a photo could not be uploaded: ${ApiException.from(e).message} '
              'Remove it, or press Save to try again.');
        }
        _photos.removeAt(0);
      }
      if (!mounted) return;
      toast(context, 'Homework saved');
      Navigator.pop(context, true);
    } catch (e) {
      if (mounted) setState(() => _error = ApiException.from(e).message);
    } finally {
      if (mounted) setState(() => _saving = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final d = widget.day;
    final subjects = homeworkSubjects(_chosen);
    final fixed = widget.item != null || _savedIds != null || _saving;
    return PopScope(
      canPop: !_saving && _savedIds == null,
      onPopInvokedWithResult: (didPop, _) {
        // Saved but a photo failed: the list still has to be refreshed
        if (!didPop && !_saving) Navigator.pop(context, true);
      },
      child: Scaffold(
        appBar: AppBar(
          title: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
            Text(widget.item == null ? 'Add homework' : 'Edit homework'),
            Text(hwDay(d.date), style: theme.textTheme.bodySmall),
          ]),
        ),
        body: ListView(padding: const EdgeInsets.fromLTRB(16, 12, 16, 24), children: [
          if (_error != null)
            Padding(padding: const EdgeInsets.only(bottom: 12), child: Text(_error!, style: TextStyle(color: theme.colorScheme.error))),
          Text(widget.item == null ? 'Classes' : 'Class', style: theme.textTheme.labelLarge),
          Wrap(spacing: 8, children: [
            for (final c in d.classes)
              if (widget.item == null || c.id == widget.item!.classId)
                FilterChip(
                  label: Text(c.name),
                  selected: _classIds.contains(c.id),
                  onSelected: fixed
                      ? null
                      : (v) => setState(() {
                            v ? _classIds.add(c.id) : _classIds.remove(c.id);
                            _fixSubject();
                          }),
                ),
          ]),
          if (widget.item == null && d.classes.length > 1)
            Text('Choose several to give the same homework to each.', style: theme.textTheme.bodySmall),
          const SizedBox(height: 16),
          DropdownButtonFormField<String>(
            key: ValueKey('$_subject|${_classIds.join(',')}'),
            value: _subject,
            isExpanded: true,
            decoration: InputDecoration(
              labelText: 'Subject',
              helperText: _classIds.isEmpty
                  ? 'Choose a class first'
                  : subjects.isEmpty && !_canType
                      ? 'You have no subject common to these classes.'
                      : null,
            ),
            items: [
              for (final s in subjects) DropdownMenuItem(value: s, child: Text(s)),
              if (_canType && _classIds.isNotEmpty) const DropdownMenuItem(value: _other, child: Text('Other (type it)')),
            ],
            onChanged: _saving ? null : (v) => setState(() => _subject = v),
          ),
          if (_subject == _other) ...[
            const SizedBox(height: 12),
            TextField(
              controller: _typed,
              enabled: !_saving,
              maxLength: 100,
              textCapitalization: TextCapitalization.sentences,
              decoration: const InputDecoration(labelText: 'Subject name', hintText: 'e.g. Maths', counterText: ''),
            ),
          ],
          const SizedBox(height: 16),
          TextField(
            controller: _text,
            enabled: !_saving,
            minLines: 3,
            maxLines: 8,
            maxLength: 2000,
            textCapitalization: TextCapitalization.sentences,
            decoration: const InputDecoration(labelText: 'Homework', hintText: 'e.g. Page 42, sums 1 to 10. Learn table 7.'),
          ),
          ListTile(
            contentPadding: EdgeInsets.zero,
            leading: const Icon(Icons.event_outlined),
            title: const Text('Due date'),
            trailing: Text(hwDay(_due), style: const TextStyle(fontWeight: FontWeight.w700, fontSize: 15)),
            onTap: _saving
                ? null
                : () async {
                    final first = ymdToDate(d.date);
                    final picked = await showDatePicker(
                        context: context, initialDate: ymdToDate(_due), firstDate: first, lastDate: first.add(const Duration(days: 90)));
                    if (picked != null) setState(() => _due = dateToYmd(picked));
                  },
          ),
          const SizedBox(height: 8),
          Text('Photos (optional)', style: theme.textTheme.labelLarge),
          for (final f in _kept)
            ListTile(
              contentPadding: EdgeInsets.zero,
              leading: Icon(f.isPdf ? Icons.picture_as_pdf_outlined : Icons.image_outlined),
              title: Text(f.fileName, maxLines: 1, overflow: TextOverflow.ellipsis),
              trailing: IconButton(
                icon: const Icon(Icons.close),
                tooltip: 'Remove',
                onPressed: _saving
                    ? null
                    : () => setState(() {
                          _kept.remove(f);
                          _removed.add(f.id);
                        }),
              ),
            ),
          for (final p in _photos)
            ListTile(
              contentPadding: EdgeInsets.zero,
              leading: ClipRRect(borderRadius: BorderRadius.circular(6), child: Image.memory(p.bytes, width: 44, height: 44, fit: BoxFit.cover)),
              title: Text(p.name, maxLines: 1, overflow: TextOverflow.ellipsis),
              trailing: IconButton(
                  icon: const Icon(Icons.close), tooltip: 'Remove', onPressed: _saving ? null : () => setState(() => _photos.remove(p))),
            ),
          if (_kept.length + _photos.length < _maxFiles)
            Align(
              alignment: Alignment.centerLeft,
              child: OutlinedButton.icon(
                onPressed: _saving
                    ? null
                    : () async {
                        final p = await pickPhoto(context);
                        if (p != null && mounted) setState(() => _photos.add(p));
                      },
                icon: const Icon(Icons.add_a_photo_outlined),
                label: const Text('Add photo'),
              ),
            ),
          const SizedBox(height: 4),
          Text('Up to $_maxFiles files. PDFs can be attached on the website.', style: theme.textTheme.bodySmall),
        ]),
        bottomNavigationBar: SafeArea(
          child: Padding(
            padding: const EdgeInsets.all(12),
            child: FilledButton(onPressed: _saving ? null : _save, child: Text(_saving ? 'Saving…' : 'Save')),
          ),
        ),
      ),
    );
  }
}
