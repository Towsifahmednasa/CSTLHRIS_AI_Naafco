import { useState } from 'react';
import { useSearchParams } from 'react-router-dom';
import { api, useApi, type ApiProgram, type OwnRole, type Webhook, type WebhookDelivery } from '../api';
import { useI18n } from '../i18n';
import { Card, Check, ErrorNote, Field, FormDialog, Loaded, Page, Pager, Tabs, today, useMessage, useSave, useSend } from '../ui';
import { Once, useRoleName } from './Accounts';

const tabs = ['programs', 'webhooks'] as const;
const tones: Record<WebhookDelivery['state'], string> = { Waiting: 'wait', Delivered: 'good', Failed: 'bad' };

export function Integration() {
  const { t } = useI18n();
  const [params, setParams] = useSearchParams();
  const tab = tabs.find((x) => x === params.get('tab')) ?? 'programs';
  return (
    <Page title={t('int.title')} note={t('int.note')}>
      <Tabs names={tabs.map((x) => [x, t(`int.tab.${x}`)])} current={tab} onChange={(next) => setParams(next === 'programs' ? {} : { tab: next }, { replace: true })} />
      {tab === 'programs' ? <Programs /> : <Webhooks />}
    </Page>
  );
}

function Programs() {
  const { t, date, time } = useI18n();
  const programs = useApi<ApiProgram[]>('/access/clients');
  const roles = useApi<OwnRole[]>('/access/roles');
  const roleName = useRoleName();
  const [editing, setEditing] = useState<ApiProgram | 'new'>();
  const [renewing, setRenewing] = useState<ApiProgram>();
  const [secret, setSecret] = useState<{ clientId: string; secret: string }>();
  return (
    <>
      {secret && <Once note={t('int.secretNote')} items={[['client_id', secret.clientId], ['client_secret', secret.secret]]} onClose={() => setSecret(undefined)} />}
      <Card title={t('int.tab.programs')} actions={<button className="primary" disabled={!roles.data?.length} onClick={() => setEditing('new')}>{t('int.addProgram')}</button>}>
        <p className="hint">{t('int.programsNote')} {roles.data?.length === 0 && t('int.roleFirst')}</p>
        <p className="hint">{t('int.tokenAddress')} <code>{location.origin}/api/v1/oauth/token</code></p>
        <Loaded query={programs}>{(list) => list.length === 0 ? <p className="empty">{t('listEmpty')}</p> : (
          <div className="scroll"><table>
            <thead><tr>{(['name', 'roles', 'int.lastUsed', 'int.expires', 'state'] as const).map((h) => <th key={h}>{t(h)}</th>)}<td /></tr></thead>
            <tbody>{list.map((p) => {
              const isOver = p.expiresOn !== null && p.expiresOn < today();
              return (
                <tr key={p.id}><td><b>{p.name}</b><br /><small><bdi>{p.clientId}</bdi></small></td><td>{roleName(roles.data?.find((r) => r.id === p.roleId))}</td><td>{p.lastUsedAt ? time(p.lastUsedAt) : '–'}</td>
                  <td>{p.expiresOn ? date(p.expiresOn) : t('noEnd')}</td>
                  <td><span className={`status ${p.isActive && !isOver ? 'good' : ''}`}>{t(p.isActive && !isOver ? 'open' : 'closed')}</span>{p.oldSecretUntil && <><br /><small>{t('int.oldUntil', { at: time(p.oldSecretUntil) })}</small></>}</td>
                  <td className="row-actions"><button className="link" onClick={() => setEditing(p)}>{t('edit')}</button><button className="link" onClick={() => setRenewing(p)}>{t('int.newSecret')}</button></td></tr>
              );
            })}</tbody>
          </table></div>
        )}</Loaded>
      </Card>
      {editing && roles.data && <ProgramDialog program={editing === 'new' ? undefined : editing} roles={roles.data} onClose={() => setEditing(undefined)} onSecret={setSecret} />}
      {renewing && <SecretDialog program={renewing} onClose={() => setRenewing(undefined)} onSecret={setSecret} />}
    </>
  );
}

function ProgramDialog({ program, roles, onClose, onSecret }: { program?: ApiProgram; roles: OwnRole[]; onClose: () => void; onSecret: (s: { clientId: string; secret: string }) => void }) {
  const { t } = useI18n();
  const roleName = useRoleName();
  const save = useSave((form) => {
    const body = { name: form.get('name'), roleId: form.get('roleId'), expiresOn: form.get('expiresOn') || null, isActive: !program || form.has('isActive') };
    return program ? api.put<{ clientId?: string; secret?: string }>(`/access/clients/${program.id}`, body) : api.post<{ clientId?: string; secret?: string }>('/access/clients', body);
  }, (r) => { if (r.secret) onSecret({ clientId: r.clientId!, secret: r.secret }); onClose(); });
  return (
    <FormDialog title={program?.name ?? t('int.addProgram')} submit={t('save')} onClose={onClose} error={save.error} busy={save.isPending} onSubmit={(form) => save.mutate(form)}>
      <Field label={t('name')}><input name="name" required maxLength={100} defaultValue={program?.name} /></Field>
      <Field label={t('int.mayDo')}><select name="roleId" required defaultValue={program?.roleId ?? ''}><option value="" disabled>{t('choose')}</option>{roles.map((r) => <option key={r.id} value={r.id}>{roleName(r)}</option>)}</select></Field>
      <Field label={t('int.expires')}><input name="expiresOn" type="date" defaultValue={program?.expiresOn ?? ''} /></Field>
      {program && <Check name="isActive" on={program.isActive}>{t('open')}</Check>}
    </FormDialog>
  );
}

function SecretDialog({ program, onClose, onSecret }: { program: ApiProgram; onClose: () => void; onSecret: (s: { clientId: string; secret: string }) => void }) {
  const { t } = useI18n();
  const send = useSend((form: FormData) => api.post<{ clientId: string; secret: string }>(`/access/clients/${program.id}/secret`, { endOldNow: form.has('endOldNow') }), (r) => { onSecret(r); onClose(); });
  return (
    <FormDialog title={`${t('int.newSecret')}: ${program.name}`} submit={t('int.newSecret')} onClose={onClose} error={send.error} busy={send.isPending} onSubmit={(form) => send.mutate(form)}>
      <p className="wide">{t('int.newSecretNote')}</p><Check name="endOldNow">{t('int.endOldNow')}</Check>
    </FormDialog>
  );
}

type Hooks = { kinds: string[]; items: Webhook[] };

function Webhooks() {
  const { t, n, time, label } = useI18n();
  const message = useMessage();
  const hooks = useApi<Hooks>('/integration/webhooks', true, 30);
  const [editing, setEditing] = useState<Webhook | 'new'>();
  const [showing, setShowing] = useState<Webhook>();
  const [key, setKey] = useState<string>();
  const test = useSend((h: Webhook) => api.post(`/integration/webhooks/${h.id}/test`, {}), () => message(t('int.testSent')));
  return (
    <>
      {key && <Once note={t('int.keyNote')} items={[[t('int.key'), key]]} onClose={() => setKey(undefined)} />}
      <Card title={t('int.tab.webhooks')} actions={<button className="primary" onClick={() => setEditing('new')}>{t('int.addWebhook')}</button>}>
        <p className="hint">{t('int.webhooksNote')}</p>
        <ErrorNote error={test.error} />
        <Loaded query={hooks}>{({ items }) => items.length === 0 ? <p className="empty">{t('listEmpty')}</p> : (
          <ul className="requests">{items.map((h) => (
            <li key={h.id}><button className="link" onClick={() => setShowing(h)}>{h.name}</button><span><bdi>{h.address}</bdi></span><span>{h.events.map((e) => label(`event.${e}`, e)).join(' · ')}</span>
              {h.lastDeliveredAt && <small>{t('int.lastDelivered', { at: time(h.lastDeliveredAt) })}</small>}
              {h.failed > 0 && <span className="status bad">{t('int.failedN', { n: n(h.failed) })}</span>}
              {!h.isActive && <span className="status">{t('closed')}</span>}
              <button className="link" disabled={!h.isActive || test.isPending} onClick={() => test.mutate(h)}>{t('int.test')}</button><button className="link" onClick={() => setEditing(h)}>{t('edit')}</button></li>
          ))}</ul>
        )}</Loaded>
      </Card>
      {showing && <Deliveries key={showing.id} hook={showing} />}
      {editing && hooks.data && <WebhookDialog hook={editing === 'new' ? undefined : editing} kinds={hooks.data.kinds} onClose={() => setEditing(undefined)} onKey={setKey} />}
    </>
  );
}

function WebhookDialog({ hook, kinds, onClose, onKey }: { hook?: Webhook; kinds: string[]; onClose: () => void; onKey: (key: string) => void }) {
  const { t, label } = useI18n();
  const message = useMessage();
  const save = useSave((form) => {
    const body = { name: form.get('name'), address: form.get('address'), events: form.getAll('events'), isActive: !hook || form.has('isActive') };
    return hook ? api.put<{ key?: string }>(`/integration/webhooks/${hook.id}`, body) : api.post<{ key?: string }>('/integration/webhooks', body);
  }, (r) => { if (r.key) onKey(r.key); onClose(); });
  const renew = useSend(() => api.post<{ key: string }>(`/integration/webhooks/${hook!.id}/key`, {}), (r) => { onKey(r.key); onClose(); });
  const remove = useSend(() => api.remove(`/integration/webhooks/${hook!.id}`), () => { message(t('saved')); onClose(); });
  return (
    <FormDialog title={hook?.name ?? t('int.addWebhook')} submit={t('save')} onClose={onClose} error={save.error ?? renew.error ?? remove.error} busy={save.isPending} onSubmit={(form) => save.mutate(form)}>
      <Field label={t('name')}><input name="name" required maxLength={100} defaultValue={hook?.name} /></Field>
      <Field label={t('int.address')}><input name="address" type="url" required pattern="https://.*" placeholder="https://" defaultValue={hook?.address} /></Field>
      <fieldset className="wide"><legend>{t('int.events')}</legend>{kinds.map((k) => <label key={k}><input type="checkbox" name="events" value={k} defaultChecked={hook?.events.includes(k)} /> {label(`event.${k}`, k)} <small>{k}</small></label>)}</fieldset>
      {hook && <Check name="isActive" on={hook.isActive}>{t('open')}</Check>}
      {hook && <div className="wide actions"><button type="button" disabled={renew.isPending} onClick={() => renew.mutate(undefined)}>{t('int.newKey')}</button><button type="button" className="danger" disabled={remove.isPending} onClick={() => remove.mutate(undefined)}>{t('int.removeWebhook')}</button></div>}
    </FormDialog>
  );
}

function Deliveries({ hook }: { hook: Webhook }) {
  const { t, n, time, label } = useI18n();
  const [page, setPage] = useState(1);
  const list = useApi<{ total: number; items: WebhookDelivery[] }>(`/integration/webhooks/${hook.id}/deliveries?page=${page}`, true, 15);
  const again = useSend((id: string) => api.post(`/integration/deliveries/${id}/again`, {}));
  return (
    <Card title={t('int.messages', { name: hook.name })}>
      <ErrorNote error={again.error} />
      <Loaded query={list}>{(l) => l.items.length === 0 ? <p className="empty">{t('int.noMessages')}</p> : (
        <>
          <ul className="requests">{l.items.map((d) => (
            <li key={d.id}><details><summary>{label(`event.${d.kind}`, d.kind)} · {time(d.at)}</summary><pre>{JSON.stringify(JSON.parse(d.body), null, 2)}</pre></details>
              <span>{t('int.triesN', { n: n(d.tries) })}{d.problem && ` · ${d.problem}`}{d.nextAt && d.tries > 0 && ` · ${t('int.nextAt', { at: time(d.nextAt) })}`}</span>
              <span className={`status ${tones[d.state]}`}>{t(`int.state.${d.state}`)}</span>{d.state === 'Failed' && <button className="link" disabled={again.isPending} onClick={() => again.mutate(d.id)}>{t('int.again')}</button>}</li>
          ))}</ul>
          <Pager total={l.total} size={20} page={page} onChange={setPage} />
        </>
      )}</Loaded>
    </Card>
  );
}
