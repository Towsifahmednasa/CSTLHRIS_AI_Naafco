import { useState } from 'react';
import { Link, useNavigate } from 'react-router-dom';
import { api, useApi, type Application, type PoolPerson } from '../api';
import { useI18n } from '../i18n';
import { Card, ErrorNote, Field, FormDialog, Loaded, Status, useMessage, useSend } from '../ui';

const words = (p: PoolPerson) => [p.fullName, p.poolNote, ...p.applications.map((a) => a.position)].join(' ').toLowerCase();

/** People worth another call. With a requisition, one press brings them into it. */
export function Pool({ requisitionId }: { requisitionId?: string }) {
  const { t, date } = useI18n();
  const navigate = useNavigate();
  const [find, setFind] = useState('');
  const pool = useApi<PoolPerson[]>('/recruitment/pool');
  const add = useSend((id: string) => api.post<{ id: string }>(`/recruitment/requisitions/${requisitionId}/pool/${id}`, {}), ({ id }) => navigate(`/applications/${id}`));
  return (
    <Card title={t('pool')}>
      <p className="hint">{t('pool.note')}</p>
      <div className="filters"><Field label={t('search')}><input type="search" value={find} onChange={(e) => setFind(e.target.value)} /></Field></div>
      <ErrorNote error={add.error} />
      <Loaded query={pool}>{(all) => {
        const rows = all.filter((p) => words(p).includes(find.trim().toLowerCase()));
        return rows.length === 0 ? <p className="empty">{t('pool.none')}</p> : (
          <div className="scroll">
            <table>
              <thead><tr><th>{t('candidate')}</th><th>{t('pool.why')}</th><th>{t('pool.before')}</th><th>{t('keepUntil')}</th>{requisitionId && <th />}</tr></thead>
              <tbody>{rows.map((p) => (
                <tr key={p.id}>
                  <td><b>{p.fullName}</b><br /><small><bdi>{[p.email, p.phone].filter(Boolean).join(' · ')}</bdi></small></td>
                  <td>{p.poolNote}</td>
                  <td>{p.applications.map((a) => <div key={a.id}><Link to={`/applications/${a.id}`}>{a.position}</Link> <Status value={a.stage} />{a.criteria > 0 && <small> {t('criteriaMet', { met: a.met, all: a.criteria })}</small>}</div>)}</td>
                  <td>{date(p.keepUntil)}</td>
                  {requisitionId && <td><button disabled={add.isPending} onClick={() => add.mutate(p.id)}>{t('pool.add')}</button></td>}
                </tr>
              ))}</tbody>
            </table>
          </div>
        );
      }}</Loaded>
    </Card>
  );
}

export function PoolDialog({ application: a, onClose }: { application: Application; onClose: () => void }) {
  const { t } = useI18n();
  const message = useMessage();
  const send = useSend((body: { isIn: boolean; note?: unknown }) => api.put(`/recruitment/candidates/${a.candidateId}/pool`, body), () => { message(t('saved')); onClose(); });
  return (
    <FormDialog title={t('pool')} submit={t('save')} onSubmit={(form) => send.mutate({ isIn: true, note: form.get('note') })} onClose={onClose} error={send.error} busy={send.isPending}>
      <p className="hint wide">{t('pool.note')}</p>
      <div className="wide"><Field label={t('pool.why')}><textarea name="note" maxLength={1000} defaultValue={a.pool?.note ?? ''} /></Field></div>
      {a.pool && <button type="button" className="danger" disabled={send.isPending} onClick={() => send.mutate({ isIn: false })}>{t('pool.remove')}</button>}
    </FormDialog>
  );
}
