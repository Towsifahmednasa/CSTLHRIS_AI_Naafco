import { useEffect, useState } from 'react';
import { api } from '../api';
import { useI18n } from '../i18n';
import { Field, FormDialog, useSave } from '../ui';

const side = 320;

/** The middle of a picture as a small square, so that a photo from a phone needs no other program. */
async function squared(file: File): Promise<Blob> {
  const picture = await createImageBitmap(file, { imageOrientation: 'from-image' });
  const cut = Math.min(picture.width, picture.height);
  const canvas = Object.assign(document.createElement('canvas'), { width: side, height: side });
  // A portrait has the face above the middle.
  canvas.getContext('2d')!.drawImage(picture, (picture.width - cut) / 2, (picture.height - cut) / 3, cut, cut, 0, 0, side, side);
  return new Promise((done, fail) => canvas.toBlob((blob) => (blob ? done(blob) : fail(new Error())), 'image/jpeg', 0.88));
}

export function PhotoDialog({ id, has, onClose }: { id: string; has: boolean; onClose: () => void }) {
  const { t } = useI18n();
  const [picture, setPicture] = useState<{ blob: Blob; url: string }>();
  const [unreadable, setUnreadable] = useState(false);
  useEffect(() => () => { if (picture) URL.revokeObjectURL(picture.url); }, [picture]);
  const save = useSave(() => {
    if (!picture) return api.remove(`/employees/${id}/photo`);
    const form = new FormData();
    form.set('file', picture.blob, 'photo.jpg');
    return api.post(`/employees/${id}/photo`, form);
  }, onClose);
  const choose = async (file?: File) => {
    setUnreadable(false);
    if (!file) return setPicture(undefined);
    try { const blob = await squared(file); setPicture({ blob, url: URL.createObjectURL(blob) }); } catch { setPicture(undefined); setUnreadable(true); }
  };
  return (
    <FormDialog title={t('photo.change')} submit={t(picture || !has ? 'save' : 'photo.remove')} onClose={onClose} error={save.error} busy={save.isPending || (!picture && !has)} onSubmit={(form) => save.mutate(form)}>
      <div className="wide"><Field label={t('photo.file')}><input type="file" accept="image/jpeg,image/png" onChange={(e) => void choose(e.target.files?.[0])} /></Field></div>
      {picture && <img className="photo-preview" src={picture.url} alt={t('photo.preview')} />}
      {unreadable && <p className="wide error">{t('error.photo.file')}</p>}
      <p className="wide hint">{t('photo.middle')}</p>
    </FormDialog>
  );
}
