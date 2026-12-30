import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:intl/intl.dart';

import '../data/homework.dart';
import '../data/school_models.dart';
import 'school_widgets.dart';

/// "Sat 21 Nov"
String hwDay(String ymd) => DateFormat('EEE d MMM').format(ymdToDate(ymd));

/// "16:30" → "4:30 pm"
String clock12(String hhmm) {
  final p = hhmm.split(':');
  final h = p.length == 2 ? int.tryParse(p[0]) : null;
  if (h == null) return hhmm;
  return '${h % 12 == 0 ? 12 : h % 12}:${p[1]} ${h < 12 ? 'am' : 'pm'}';
}

/// The attachments of one homework; tapping opens the file on the phone.
class HomeworkFiles extends ConsumerWidget {
  const HomeworkFiles({super.key, required this.files});
  final List<HomeworkFile> files;

  @override
  Widget build(BuildContext context, WidgetRef ref) => Wrap(spacing: 8, children: [
        for (final f in files)
          ActionChip(
            avatar: Icon(f.isPdf ? Icons.picture_as_pdf_outlined : Icons.image_outlined, size: 18),
            label: ConstrainedBox(
              constraints: const BoxConstraints(maxWidth: 200),
              child: Text(f.fileName, overflow: TextOverflow.ellipsis),
            ),
            onPressed: () => openBytes(context, () => ref.read(homeworkRepositoryProvider).file(f.id), f.fileName),
          ),
      ]);
}
