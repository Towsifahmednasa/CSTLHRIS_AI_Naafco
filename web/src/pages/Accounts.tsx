import { useState } from 'react';
import { useSearchParams } from 'react-router-dom';
import { api, useApi, type Account, type AreaKey, type Department, type Grant, type OwnRole, type Role, type SecurityRules, type SecuritySetup, type SignInEventKind, type SignInEvents } from '../api';
import { useI18n } from '../i18n';
import { Card, Check, ErrorNote, Facts, Field, FormDialog, Loaded, Page, Pager, PersonPicker, Tabs, useDelayed, useMessage, useSave, useSend, type Choice } from '../ui';

const roles: Role[] = ['HrAdmin', 'HrHead', 'Payroll', 'TrainingManager', 'CaseHandler', 'HelpdeskAgent', 'AssetManager', 'ComplianceOfficer', 'Management', 'Auditor', 'Administrator'];
const tabs = ['users', 'roles', 'rules', 'events'] as const;
const eventTones: Record<SignInEventKind, string> = {
  SignedIn: 'good', ProgramSignedIn: 'good', WrongPassword: 'wait', WrongCode: 'wait', Locked: 'bad', Refused: 'bad', ProgramRefused: 'bad', PasswordChanged: 'info', PasswordReset: 'info',
  SecondStepOn: 'good', SecondStepOff: 'wait', SecondStepReset: 'wait', RecoveryCodeUsed: 'wait', SignedOutEverywhere: '',
};

export const useRoleName = () => {
  const { language } = useI18n();
  return (role?: OwnRole) => (role ? (language === 'bn' && role.nameBn) || role.name : '');
};

export function Accounts() {
  const { t } = useI18n();
  const [params, setParams] = useSearchParams();
  const tab = tabs.find((x) => x === params.get('tab')) ?? 'users';
  return (
    <Page title={t('accounts')} note={t('accountsNote')}>
      <Tabs names={tabs.map((x) => [x, t(`acc.tab.${x}`)])} current={tab} onChange={(next) => setParams(next === 'users' ? {} : { tab: next }, { replace: true })} />
      {tab === 'users' && <Users />}
      {tab === 'roles' && <OwnRoles />}
      {tab === 'rules' && <Rules />}
      {tab === 'events' && <Events />}
    </Page>
  );
}

function Users() {
  const { t, time } = useI18n();
  const message = useMessage();
  const accounts = useApi<Account[]>('/accounts');
  const own = useApi<OwnRole[]>('/access/roles');
  const roleName = useRoleName();
  const [editing, setEditing] = useState<Account | 'new'>();
  const [secret, setSecret] = useState<{ name: string; password: string }>();
  const reset = useSend((a: Account) => api.post<{ temporaryPassword: string }>(`/accounts/${a.id}/password`, {}),
    (result, a) => setSecret({ name: a.userName, password: result.temporaryPassword }));
  const forget = useSend(({ account, what }: { account: Account; what: 'app' | 'sso' }) => api.post(`/accounts/${account.id}/${what}/reset`, {}), () => message(t('saved')));
  return (
    <>
      {secret && <Card><p>{t('passwordOnce', { name: secret.name })}</p><p><code>{secret.password}</code></p></Card>}
      <ErrorNote error={reset.error ?? forget.error} />
      <Card title={t('acc.tab.users')} actions={<button className="primary" onClick={() => setEditing('new')}>{t('addAccount')}</button>}>
        <Loaded query={accounts}>{(list) => (
          <div className="scroll">
            <table>
              <thead><tr>{(['userName', 'name', 'linkedEmployee', 'roles', 'acc.lastSignIn', 'my.secondStep', 'state'] as const).map((h) => <th key={h}>{t(h)}</th>)}<td /></tr></thead>
              <tbody>
                {list.map((a) => (
                  <tr key={a.id}>
                    <td><bdi>{a.userName}</bdi></td><td>{a.displayName}</td><td>{a.employee ?? '–'}</td>
                    <td>{[...a.roles.map((r) => t(r)), ...a.customRoleIds.map((id) => roleName(own.data?.find((r) => r.id === id)))].filter(Boolean).join(', ') || '–'}</td>
                    <td>{a.lastSignInAt ? time(a.lastSignInAt) : '–'}</td>
                    <td>{a.hasSecondStep ? t('my.on') : '–'}{a.hasSso && <small> SSO</small>}</td>
                    <td><span className={`status ${!a.isActive ? '' : a.isLocked ? 'bad' : 'good'}`}>{t(!a.isActive ? 'closed' : a.isLocked ? 'locked' : 'open')}</span></td>
                    <td className="row-actions">
                      <button className="link" onClick={() => setEditing(a)}>{t('edit')}</button>
                      <button className="link" disabled={reset.isPending} onClick={() => reset.mutate(a)}>{t('resetPassword')}</button>
                      {a.hasSecondStep && <button className="link" disabled={forget.isPending} onClick={() => forget.mutate({ account: a, what: 'app' })}>{t('acc.resetApp')}</button>}
                      {a.hasSso && <button className="link" disabled={forget.isPending} onClick={() => forget.mutate({ account: a, what: 'sso' })}>{t('acc.resetSso')}</button>}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}</Loaded>
      </Card>
      {editing && own.data && (
        <AccountDialog account={editing === 'new' ? undefined : editing} own={own.data} onClose={() => setEditing(undefined)}
          onCreated={(name, password) => setSecret({ name, password })} />
      )}
    </>
  );
}

function AccountDialog({ account, own, onClose, onCreated }: { account?: Account; own: OwnRole[]; onClose: () => void; onCreated: (name: string, password: string) => void }) {
  const { t } = useI18n();
  const message = useMessage();
  const roleName = useRoleName();
  const [employee, setEmployee] = useState<Choice | null>(account?.employmentId ? { id: account.employmentId, name: account.employee ?? '' } : null);
  const send = useSend(
    (body: { userName: string }) => account
      ? api.put<{ temporaryPassword?: string }>(`/accounts/${account.id}`, body)
      : api.post<{ temporaryPassword?: string }>('/accounts', body),
    (result, body) => {
      if (result.temporaryPassword) onCreated(body.userName, result.temporaryPassword);
      message(t('saved'));
      onClose();
    });
  const submit = (form: FormData) => {
    const body = {
      userName: account?.userName ?? String(form.get('userName')), displayName: form.get('displayName'), employmentId: employee?.id ?? null,
      roles: form.getAll('roles'), customRoleIds: form.getAll('own'), isActive: !account || form.has('isActive'),
    };
    send.mutate(body);
  };
  return (
    <FormDialog title={account?.userName ?? t('addAccount')} submit={t('save')} onSubmit={submit} onClose={onClose} error={send.error} busy={send.isPending}>
      {!account && <Field label={t('userName')}><input name="userName" required maxLength={100} pattern="\S+" autoCapitalize="none" /></Field>}
      <Field label={t('name')}><input name="displayName" required maxLength={200} defaultValue={account?.displayName} /></Field>
      <PersonPicker label={t('linkedEmployee')} value={employee} onChange={setEmployee} />
      <fieldset>
        <legend>{t('acc.fixedRoles')}</legend>
        {roles.map((r) => <label key={r}><input type="checkbox" name="roles" value={r} defaultChecked={account?.roles.includes(r)} /> {t(r)}</label>)}
      </fieldset>
      {own.length > 0 && (
        <fieldset>
          <legend>{t('acc.tab.roles')}</legend>
          {own.map((r) => <label key={r.id}><input type="checkbox" name="own" value={r.id} defaultChecked={account?.customRoleIds.includes(r.id)} /> {roleName(r)}</label>)}
        </fieldset>
      )}
      {account && <label><input type="checkbox" name="isActive" defaultChecked={account.isActive} /> {t('open')}</label>}
    </FormDialog>
  );
}

function OwnRoles() {
  const { t, n } = useI18n();
  const list = useApi<OwnRole[]>('/access/roles');
  const units = useApi<Department[]>('/organization/departments');
  const roleName = useRoleName();
  const [editing, setEditing] = useState<OwnRole | 'new'>();
  return (
    <Card title={t('acc.tab.roles')} actions={<button className="primary" onClick={() => setEditing('new')}>{t('acc.addRole')}</button>}>
      <p className="hint">{t('acc.rolesNote')}</p>
      <Loaded query={list}>{(all) => all.length === 0 ? <p className="empty">{t('listEmpty')}</p> : (
        <ul className="requests">{all.map((r) => (
          <li key={r.id}><button className="link" onClick={() => setEditing(r)}>{roleName(r)}</button>
            <span>{r.grants.map((g) => `${t(`area.${g.area}`)}: ${t(g.role)} (${t(g.canChange ? 'acc.change' : 'acc.look')})`).join(' · ')}{r.unitIds.length > 0 && <> · <b>{t('acc.onlyUnits', { units: r.unitIds.map((id) => units.data?.find((u) => u.id === id)?.name ?? '…').join(', ') })}</b></>}</span>
            <small>{t('acc.heldBy', { people: n(r.people), programs: n(r.programs) })}</small></li>
        ))}</ul>
      )}</Loaded>
      {editing && <RoleDialog key={editing === 'new' ? 'new' : editing.id} role={editing === 'new' ? undefined : editing} onClose={() => setEditing(undefined)} />}
    </Card>
  );
}

function RoleDialog({ role, onClose }: { role?: OwnRole; onClose: () => void }) {
  const { t } = useI18n();
  const message = useMessage();
  const areas = useApi<{ key: AreaKey; roles: Role[]; canBeLimited: boolean }[]>('/access/areas');
  const units = useApi<Department[]>('/organization/departments');
  const [picked, setPicked] = useState(role?.unitIds ?? []);
  const shown = areas.data?.filter((a) => picked.length === 0 || a.canBeLimited);
  const save = useSave((form) => {
    const grants = (shown ?? []).flatMap((a) => a.roles.map((r) => ({ area: a.key, role: r, level: form.get(`${a.key}.${r}`) }))).filter((g) => g.level).map((g): Grant => ({ area: g.area, role: g.role, canChange: g.level === 'change' }));
    const body = { name: form.get('name'), nameBn: form.get('nameBn') || null, note: form.get('note') || null, grants, unitIds: picked };
    return role ? api.put(`/access/roles/${role.id}`, body) : api.post('/access/roles', body);
  }, onClose);
  const remove = useSend(() => api.remove(`/access/roles/${role!.id}`), () => { message(t('saved')); onClose(); });
  const level = (area: AreaKey, r: Role) => { const g = role?.grants.find((x) => x.area === area && x.role === r); return g ? (g.canChange ? 'change' : 'look') : ''; };
  return (
    <FormDialog title={role?.name ?? t('acc.addRole')} submit={t('save')} onClose={onClose} error={save.error ?? remove.error ?? areas.error} busy={save.isPending || !areas.data} onSubmit={(form) => save.mutate(form)}>
      <Field label={t('nameEn')}><input name="name" required maxLength={100} defaultValue={role?.name} /></Field>
      <Field label={t('nameBn')}><input name="nameBn" maxLength={100} lang="bn" defaultValue={role?.nameBn ?? ''} /></Field>
      <div className="wide"><Field label={t('note')}><input name="note" maxLength={500} defaultValue={role?.note ?? ''} /></Field></div>
      <div className="wide"><Field label={t('acc.within')}><select value="" onChange={(e) => setPicked([...picked, e.target.value])}><option value="">{t(picked.length ? 'acc.addUnit' : 'acc.wholeCompany')}</option>
        {units.data?.filter((u) => !picked.includes(u.id)).map((u) => <option key={u.id} value={u.id}>{u.name}</option>)}</select></Field></div>
      {picked.length > 0 && <div className="wide actions">{picked.map((id) => <button type="button" key={id} onClick={() => setPicked(picked.filter((x) => x !== id))}>{units.data?.find((u) => u.id === id)?.name ?? '…'} ×</button>)}</div>}
      <p className="hint wide">{t(picked.length > 0 ? 'acc.withinNote' : 'acc.grantsNote')}</p>
      <div className="wide grants">
        {shown?.map((a) => (
          <fieldset key={a.key}>
            <legend>{t(`area.${a.key}`)}</legend>
            {a.roles.map((r) => (
              <label key={r}><span>{t('acc.likeRole', { role: t(r) })}</span>
                <select name={`${a.key}.${r}`} defaultValue={level(a.key, r)}><option value="">–</option><option value="look">{t('acc.look')}</option><option value="change">{t('acc.change')}</option></select></label>
            ))}
          </fieldset>
        ))}
      </div>
      {role && <button type="button" className="danger" disabled={remove.isPending} onClick={() => remove.mutate(undefined)}>{t('acc.removeRole')}</button>}
    </FormDialog>
  );
}

function Rules() {
  const query = useApi<SecuritySetup>('/access/security');
  return <Loaded query={query}>{(s) => <RulesForm key={JSON.stringify(s.data)} setup={s} />}</Loaded>;
}

function RulesForm({ setup: s }: { setup: SecuritySetup }) {
  const { t, n } = useI18n();
  const [isOn, setIsOn] = useState(s.data.sso.isOn);
  const save = useSave((form) => {
    const text = (name: string) => String(form.get(name) ?? '').trim();
    const data: SecurityRules = {
      leastPassword: Number(form.get('leastPassword')), sessionHours: Number(form.get('sessionHours')), secondStep: form.get('secondStep') as SecurityRules['secondStep'], onlySso: form.has('onlySso'),
      sso: { isOn, authority: text('authority') || s.data.sso.authority, clientId: text('clientId') || s.data.sso.clientId, claim: text('claim') || s.data.sso.claim, buttonText: text('buttonText') || s.data.sso.buttonText },
    };
    return api.put('/access/security', { data, ssoSecret: text('ssoSecret') || null });
  });
  return (
    <form onSubmit={(e) => { e.preventDefault(); save.mutate(new FormData(e.currentTarget)); }}>
      <Card title={t('acc.tab.rules')}>
        <div className="form">
          <Field label={t('acc.leastPassword')}><input name="leastPassword" type="number" min={12} max={64} required defaultValue={s.data.leastPassword} /></Field>
          <Field label={t('acc.sessionHours')}><input name="sessionHours" type="number" min={1} max={24} required defaultValue={s.data.sessionHours} /></Field>
          <Field label={t('acc.whoSecond')}><select name="secondStep" defaultValue={s.data.secondStep}>{(['Nobody', 'Privileged', 'Everybody'] as const).map((x) => <option key={x} value={x}>{t(`acc.second.${x}`)}</option>)}</select></Field>
        </div>
        <p className="hint">{t('acc.secondNote', { with: n(s.withSecondStep), of: n(s.accounts) })}</p>
      </Card>
      <Card title={t('acc.sso')}>
        <p className="hint">{t('acc.ssoNote')}</p>
        <label className="check"><input type="checkbox" checked={isOn} onChange={(e) => setIsOn(e.target.checked)} />{t('acc.ssoOn')}</label>
        {isOn && (
          <div className="form">
            <Field label={t('acc.authority')}><input name="authority" type="url" required pattern="https://.*" placeholder="https://login.microsoftonline.com/…/v2.0" defaultValue={s.data.sso.authority} /></Field>
            <Field label={t('acc.clientId')}><input name="clientId" required maxLength={200} defaultValue={s.data.sso.clientId} /></Field>
            <Field label={t(s.hasSsoSecret ? 'acc.newSsoSecret' : 'acc.ssoSecret')}><input name="ssoSecret" type="password" maxLength={500} autoComplete="off" required={!s.hasSsoSecret} /></Field>
            <Field label={t('acc.claim')}><input name="claim" required maxLength={50} defaultValue={s.data.sso.claim} /></Field>
            <Field label={t('acc.buttonText')}><input name="buttonText" required maxLength={60} defaultValue={s.data.sso.buttonText || t('acc.buttonExample')} /></Field>
            <Check name="onlySso" on={s.data.onlySso}>{t('acc.onlySso')}</Check>
            <p className="wide">{t('acc.returnAddress')} <code>{location.origin}/api/v1/sso/callback</code></p>
          </div>
        )}
      </Card>
      <ErrorNote error={save.error} />
      <div className="actions end"><button className="primary" disabled={save.isPending}>{t('save')}</button></div>
    </form>
  );
}

function Events() {
  const { t, time } = useI18n();
  const [filter, setFilter] = useState({ userId: '', kind: '' });
  const [page, setPage] = useState(1);
  const userId = useDelayed(filter.userId);
  const query = new URLSearchParams(Object.entries({ userId, kind: filter.kind, page: String(page) }).filter(([, v]) => v));
  const events = useApi<SignInEvents>(`/access/events?${query}`);
  const set = (part: Partial<typeof filter>) => { setFilter({ ...filter, ...part }); setPage(1); };
  return (
    <Card title={t('acc.tab.events')}>
      <p className="hint">{t('acc.eventsNote')}</p>
      <div className="filters">
        <Field label={t('userName')}><input type="search" value={filter.userId} onChange={(e) => set({ userId: e.target.value })} /></Field>
        <Field label={t('event')}><select value={filter.kind} onChange={(e) => set({ kind: e.target.value })}><option value="">{t('all')}</option>{(Object.keys(eventTones) as SignInEventKind[]).map((k) => <option key={k} value={k}>{t(`acc.event.${k}`)}</option>)}</select></Field>
      </div>
      <Loaded query={events}>{(e) => e.items.length === 0 ? <p className="empty">{t('listEmpty')}</p> : (
        <>
          <div className="scroll"><table>
            <thead><tr><th>{t('when')}</th><th>{t('userName')}</th><th>{t('event')}</th><th>{t('acc.fromAddress')}</th></tr></thead>
            <tbody>{e.items.map((x) => <tr key={x.id}><td>{time(x.at)}</td><td><bdi>{x.userId}</bdi></td><td><span className={`status ${eventTones[x.kind]}`}>{t(`acc.event.${x.kind}`)}</span> {x.detail}</td><td><bdi>{x.address ?? '–'}</bdi></td></tr>)}</tbody>
          </table></div>
          <Pager total={e.total} size={50} page={page} onChange={setPage} />
        </>
      )}</Loaded>
    </Card>
  );
}

/** Something that is shown a single time, such as a new secret. */
export function Once({ note, items, onClose }: { note: string; items: [string, string][]; onClose: () => void }) {
  const { t } = useI18n();
  return <Card title={t('acc.once')} actions={<button onClick={onClose}>{t('my.haveSaved')}</button>}><p>{note}</p><Facts items={items.map(([name, value]) => [name, <code className="secret">{value}</code>])} /></Card>;
}
