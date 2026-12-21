import 'package:flutter/material.dart';

/// Whose picture: students get a boy / girl / child, staff and parents a man / woman / person,
/// admin logins the admin picture (our own drawings in assets/avatars, same as the web).
enum AvatarKind { student, staff, parent, admin }

/// "Boy", "Male", "Father" → male; "Girl", "Female", "Mother" → female; anything else → not known.
bool? isMale(String? gender) {
  final g = (gender ?? '').trim().toLowerCase();
  if (const {'male', 'm', 'boy', 'father'}.contains(g)) return true;
  if (const {'female', 'f', 'girl', 'mother'}.contains(g)) return false;
  return null;
}

/// The default picture's asset path for someone without a photo; [gender] may be a parent's relationship.
String defaultAvatarAsset(AvatarKind kind, [String? gender]) {
  if (kind == AvatarKind.admin) return 'assets/avatars/admin.png';
  final male = isMale(gender);
  final name = kind == AvatarKind.student
      ? (male == null ? 'child' : male ? 'boy' : 'girl')
      : (male == null ? 'person' : male ? 'man' : 'woman');
  return 'assets/avatars/$name.png';
}

/// Round picture of a person: their [photo] when there is one, else the default picture.
class PersonAvatar extends StatelessWidget {
  const PersonAvatar({super.key, required this.kind, this.gender, this.photo, this.radius = 20});

  final AvatarKind kind;
  final String? gender;
  final ImageProvider? photo;
  final double radius;

  @override
  Widget build(BuildContext context) => CircleAvatar(
        radius: radius,
        backgroundColor: const Color(0xFFF1F5F9),
        backgroundImage: AssetImage(defaultAvatarAsset(kind, gender)),
        foregroundImage: photo,
      );
}
