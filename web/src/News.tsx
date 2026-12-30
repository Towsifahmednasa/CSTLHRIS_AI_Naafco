import { useState } from 'react';
import { Link } from 'react-router-dom';
import { api, useApi, type News as NewsList } from './api';
import { useI18n } from './i18n';
import { Icon } from './icons';
import { typeNames } from './pages/Approvals';
import { useSend } from './ui';

/** What has happened to requests that concern this person. */
export function News() {
  const { t, n, time, label, named } = useI18n();
  const [open, setOpen] = useState(false);
  const news = useApi<NewsList>('/notifications', true, 60);
  const email = useApi<{ canChoose: boolean; isOn: boolean }>('/notifications/email', open);
  const choose = useSend((isOn: boolean) => api.put('/notifications/email', { isOn }));
  const read = useSend((ids: string[] | null) => api.post('/notifications/read', { ids }));
  const unread = news.data?.unread ?? 0;
  const topic = (key: string, name: string) => (key in typeNames ? `${t(typeNames[key as keyof typeof typeNames])}: ` : key && name ? `${key} · ` : key);
  return (
    <div className="news" onKeyDown={(e) => e.key === 'Escape' && setOpen(false)}
      onBlur={(e) => !e.currentTarget.contains(e.relatedTarget) && setOpen(false)}>
      <button className="plain" aria-label={unread > 0 ? t('newsN', { n: unread }) : t('news')} title={t('news')} aria-expanded={open} onClick={() => { if (!open) news.refetch(); setOpen(!open); }}><Icon name="bell" />{unread > 0 && <span className="count">{n(unread)}</span>}</button>
      {open && (
        <div tabIndex={-1}>
          <h2>{t('news')}</h2>
          {unread > 0 && <button className="link" onClick={() => read.mutate(null)}>{t('markRead')}</button>}
          {news.data?.items.map((x) => (
            <Link key={x.id} to={x.link} className={x.isRead ? undefined : 'new'} onClick={() => { setOpen(false); if (!x.isRead) read.mutate([x.id]); }}>
              {topic(x.topic, x.name)}{named(x.name)}<small>{label(`news.${x.kind}`, x.kind)} · {time(x.at)}</small>
            </Link>
          ))}
          {news.data?.items.length === 0 && <p className="hint">{t('noNews')}</p>}
          {email.data?.canChoose && <label className="check"><input type="checkbox" checked={email.data.isOn} disabled={choose.isPending} onChange={(e) => choose.mutate(e.target.checked)} />{t('news.byEmail')}</label>}
        </div>
      )}
    </div>
  );
}
