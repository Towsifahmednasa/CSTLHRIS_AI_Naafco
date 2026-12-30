import { useState } from 'react';
import { download, useApi, type AuditRow } from '../api';
import { useI18n } from '../i18n';
import { Card, ErrorNote, Field, Loaded, Page, Pager, useDelayed, useSend } from '../ui';

const start = { userId: '', entity: '', entityId: '', action: '', from: '', to: '' };

/** Who changed what. The server decides whose values this reader may see. */
export function AuditPage() {
  const { t, time, label } = useI18n();
  const [filter, setFilter] = useState(start);
  const [page, setPage] = useState(1);
  const typed = useDelayed(filter.userId);
  const query = new URLSearchParams(Object.entries({ ...filter, userId: typed }).filter(([, v]) => v));
  const kinds = useApi<string[]>('/audit/kinds');
  const list = useApi<{ total: number; items: AuditRow[] }>(`/audit?${query}&page=${page}`);
  const file = useSend(() => download(`/audit/export.xlsx?${query}`, 'audit.xlsx'));
  const set = (part: Partial<typeof filter>) => { setFilter({ ...filter, ...part }); setPage(1); };
  return (
    <Page title={t('audit.title')} note={t('audit.note')} actions={<button disabled={file.isPending} onClick={() => file.mutate(undefined)}>{t('excel')}</button>}>
      <ErrorNote error={file.error} />
      <Card>
        <p className="hint">{t('audit.valuesNote')}</p>
        <div className="filters">
          <Field label={t('userName')}><input type="search" value={filter.userId} onChange={(e) => set({ userId: e.target.value })} /></Field>
          <Field label={t('audit.record')}><select value={filter.entity} onChange={(e) => set({ entity: e.target.value, entityId: '' })}><option value="">{t('all')}</option>{kinds.data?.map((k) => <option key={k} value={k}>{spaced(k)}</option>)}</select></Field>
          <Field label={t('audit.action')}><select value={filter.action} onChange={(e) => set({ action: e.target.value })}><option value="">{t('all')}</option>{(['Added', 'Modified', 'Deleted'] as const).map((a) => <option key={a} value={a}>{t(`audit.${a}`)}</option>)}</select></Field>
          <Field label={t('from')}><input type="date" value={filter.from} onChange={(e) => set({ from: e.target.value })} /></Field>
          <Field label={t('to')}><input type="date" value={filter.to} onChange={(e) => set({ to: e.target.value })} /></Field>
          {Object.values(filter).some(Boolean) && <button className="link" onClick={() => { setFilter(start); setPage(1); }}>{t('clear')}</button>}
        </div>
        <Loaded query={list}>{(l) => l.items.length === 0 ? <p className="empty">{t('audit.none')}</p> : (
          <>
            <div className="scroll"><table className="audit">
              <thead><tr><th>{t('when')}</th><th>{t('audit.who')}</th><th>{t('audit.record')}</th><th>{t('audit.changes')}</th></tr></thead>
              <tbody>{l.items.map((r) => (
                <tr key={r.id}><td>{time(r.at)}</td><td>{r.name ?? r.userId}{r.name && <><br /><small><bdi>{r.userId}</bdi></small></>}</td>
                  <td>{spaced(r.entity)} <span className={`status ${r.action === 'Added' ? 'good' : r.action === 'Deleted' ? 'bad' : 'info'}`}>{label(`audit.${r.action}`, r.action)}</span><br /><button className="link" onClick={() => set({ entity: r.entity, entityId: r.entityId })}>{t('audit.onlyThis')}</button></td>
                  <td>{r.closed ? <>{r.changes.map((c) => spaced(c.field)).join(', ')} <small>{t('audit.closed')}</small></> : <Values row={r} />}</td></tr>
              ))}</tbody>
            </table></div>
            <Pager total={l.total} size={50} page={page} onChange={setPage} />
          </>
        )}</Loaded>
      </Card>
    </Page>
  );
}

function Values({ row }: { row: AuditRow }) {
  const { t, n } = useI18n();
  // A new record says something about every field, most often that it is empty.
  const changes = row.changes.filter((c) => c.old || c.new);
  const list = <dl>{changes.map((c) => <div key={c.field}><dt>{spaced(c.field)}</dt><dd>{row.action !== 'Added' && <del>{c.old || '–'}</del>}{row.action === 'Modified' && ' → '}{row.action !== 'Deleted' && (c.new || '–')}</dd></div>)}</dl>;
  return changes.length > 4 ? <details><summary>{t('audit.fieldsN', { n: n(changes.length) })}</summary>{list}</details> : list;
}

/** These are the names of the records inside the program, so there is no translation: EmployeeDocument is shown as Employee document. */
const spaced = (name: string) => name.charAt(0) + name.slice(1).replace(/([a-z\d])([A-Z])/g, (_, a, b) => `${a} ${b.toLowerCase()}`);
