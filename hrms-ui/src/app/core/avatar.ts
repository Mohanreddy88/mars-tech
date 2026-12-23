/**
 * Default pictures for people without an uploaded photo (our own drawings, public/img/avatars): students get a
 * boy / girl / child, staff and parents a man / woman / person, admin logins the admin picture.
 * An uploaded photo always shows instead.
 */
export type AvatarKind = 'student' | 'staff' | 'parent' | 'admin';

const MALE = new Set(['male', 'm', 'boy', 'father']);
const FEMALE = new Set(['female', 'f', 'girl', 'mother']);

/** "Boy", "Male", "Father" → male; "Girl", "Female", "Mother" → female; anything else → not known. */
export function genderOf(value: string | null | undefined): 'male' | 'female' | null {
  const v = (value ?? '').trim().toLowerCase();
  return MALE.has(v) ? 'male' : FEMALE.has(v) ? 'female' : null;
}

/** The picture's address, e.g. "/img/avatars/girl.svg". `gender` may also be a parent's relationship. */
export function defaultAvatar(kind: AvatarKind, gender?: string | null): string {
  if (kind === 'admin') return '/img/avatars/admin.svg';
  const g = genderOf(gender);
  const name = kind === 'student'
    ? (g === 'male' ? 'boy' : g === 'female' ? 'girl' : 'child')
    : (g === 'male' ? 'man' : g === 'female' ? 'woman' : 'person');
  return `/img/avatars/${name}.svg`;
}
