import { useState } from 'react';
import { useApi, type Me } from './api';
import { useI18n } from './i18n';
import { useKept } from './Shell';
import { Field, FormDialog } from './ui';

type View = { name: string; filters: string };

/**
 * Filters of a list that this person kept under a name, on this computer.
 * @param now The filters as they stand, as one text.
 */
export function SavedViews({ list, now, onOpen }: { list: string; now: string; onOpen: (filters: string) => void }) {
  const { data: me } = useApi<Me>('/me');
  return me ? <Views key={me.userId} place={`views.${list}.${me.userId}`} now={now} onOpen={onOpen} /> : null;
}

function Views({ place, now, onOpen }: { place: string; now: string; onOpen: (filters: string) => void }) {
  const { t } = useI18n();
  const [views, setViews] = useKept<View[]>(place, []);
  const [adding, setAdding] = useState(false);
  const isNew = now !== '' && !views.some((v) => v.filters === now);
  if (views.length === 0 && !isNew) return null;
  return (
    <div className="views">
      {views.map((v) => (
        <span key={v.name} className={v.filters === now ? 'on' : undefined}>
          <button aria-pressed={v.filters === now} onClick={() => onOpen(v.filters)}>{v.name}</button>
          <button className="plain" aria-label={`${t('remove')}: ${v.name}`} title={t('remove')} onClick={() => setViews(views.filter((x) => x !== v))}>×</button>
        </span>
      ))}
      {isNew && <button className="link" onClick={() => setAdding(true)}>{t('views.keep')}</button>}
      {adding && (
        <FormDialog title={t('views.keep')} submit={t('save')} error={null} busy={false} onClose={() => setAdding(false)} onSubmit={(form) => {
          const name = String(form.get('name')).trim();
          setViews([...views.filter((v) => v.name !== name), { name, filters: now }]);
          setAdding(false);
        }}>
          <Field label={t('views.name')}><input name="name" required maxLength={40} pattern=".*\S.*" /></Field>
          <p className="wide hint">{t('views.note')}</p>
        </FormDialog>
      )}
    </div>
  );
}
