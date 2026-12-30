import { useEffect, useRef, useState } from 'react';
import { Link, useNavigate, useParams, useSearchParams } from 'react-router-dom';
import { api, download, useApi, type Audience, type Me, type Policy, type PolicyRow, type PolicyText } from '../api';
import { useI18n } from '../i18n';
import { Card, ErrorNote, Facts, Field, FormDialog, Loaded, Page, today, useMessage, useSend } from '../ui';

const audiences: Audience[] = ['Everyone', 'Managers', 'Hr'];

export function Policies({ me }: { me: Me }) {
  const { t, date } = useI18n();
  const navigate = useNavigate();
  const [adding, setAdding] = useState(false);
  const policies = useApi<PolicyRow[]>('/policies');
  const hr = me.roles.includes('HrAdmin') || me.roles.includes('HrHead');
  return (
    <Page title={t('policies')} actions={me.roles.includes('HrAdmin') && <button className="primary" onClick={() => setAdding(true)}>{t('addPolicy')}</button>}>
      {hr && <SearchState canEdit={me.roles.includes('HrAdmin')} />}
      <Card>
        <Loaded query={policies}>{(list) => list.length === 0 ? <p className="empty">{t('noPolicies')}</p> : (
          <ul className="requests">
            {list.map((p) => (
              <li key={p.id}>
                <Link to={hr ? `/policies/${p.id}/edit` : `/policies/${p.current!.id}`}>{p.title}</Link>
                <span>{p.code}{p.current && ` · ${t('version', { n: p.current.number })} · ${t('validFrom')} ${date(p.current.effectiveFrom)}`}</span>
                {p.isRetired ? <span className="status">{t('retired')}</span>
                  : !p.current ? <span className="status wait">{t('notPublished')}</span>
                  : p.needsConfirmation && me.employmentId && <span className={`status ${p.isConfirmed ? 'good' : 'wait'}`}>{t(p.isConfirmed ? 'confirmed' : 'toConfirm')}</span>}
                {hr && p.current && <Link to={`/policies/${p.current.id}`}>{t('openPolicy')}</Link>}
              </li>
            ))}
          </ul>
        )}</Loaded>
      </Card>
      {adding && <PolicyDialog onClose={() => setAdding(false)} onSaved={(id) => navigate(`/policies/${id}/edit`)} />}
    </Page>
  );
}

function SearchState({ canEdit }: { canEdit: boolean }) {
  const { t } = useI18n();
  const state = useApi<{ canPrepare: boolean; unprepared: number }>('/policies/search-state');
  const prepare = useSend(() => api.post('/policies/prepare-search', {}));
  if (!state.data?.canPrepare || state.data.unprepared === 0) return null;
  return (
    <div className="notice">
      <p>{t('searchUnprepared', { n: state.data.unprepared })}</p>
      {canEdit && <button disabled={prepare.isPending} onClick={() => prepare.mutate(undefined)}>{t('searchPrepare')}</button>}
      <ErrorNote error={prepare.error} />
    </div>
  );
}

function PolicyDialog({ policy, onClose, onSaved }: { policy?: Policy; onClose: () => void; onSaved?: (id: string) => void }) {
  const { t } = useI18n();
  const message = useMessage();
  const send = useSend((body: object) => policy ? api.put<{ id: string }>(`/policies/${policy.id}`, body) : api.post<{ id: string }>('/policies', body), ({ id }) => {
    message(t('saved'));
    onClose();
    onSaved?.(id);
  });
  const submit = (form: FormData) => send.mutate({
    code: policy?.code ?? form.get('code'), title: form.get('title'), titleBn: form.get('titleBn'), audience: form.get('audience'),
    needsConfirmation: form.has('needsConfirmation'), isRetired: form.has('isRetired'),
  });
  return (
    <FormDialog title={policy?.title ?? t('addPolicy')} submit={t('save')} onSubmit={submit} onClose={onClose} error={send.error} busy={send.isPending}>
      {!policy && <Field label={t('code')}><input name="code" required maxLength={200} /></Field>}
      <Field label={t('nameEn')}><input name="title" required maxLength={200} defaultValue={policy?.title} /></Field>
      <Field label={t('nameBn')}><input name="titleBn" lang="bn" maxLength={200} defaultValue={policy?.titleBn ?? ''} /></Field>
      <Field label={t('audience')}>
        <select name="audience" defaultValue={policy?.audience}>{audiences.map((a) => <option key={a} value={a}>{t(a)}</option>)}</select>
      </Field>
      <fieldset className="wide">
        <label><input type="checkbox" name="needsConfirmation" defaultChecked={policy?.needsConfirmation} /> {t('mustConfirm')}</label>
        {policy && <label><input type="checkbox" name="isRetired" defaultChecked={policy.isRetired} /> {t('retired')}</label>}
      </fieldset>
    </FormDialog>
  );
}

export function PolicyEditPage({ me }: { me: Me }) {
  const { t, n, date, time } = useI18n();
  const { id } = useParams();
  const navigate = useNavigate();
  const [open, setOpen] = useState<'edit' | 'version'>();
  const query = useApi<Policy>(`/policies/${id}`);
  const upload = useSend((form: FormData) => api.post<{ id: string }>(`/policies/${id}/versions`, form), (result) => navigate(`/policies/${result.id}`));
  const canEdit = me.roles.includes('HrAdmin');
  return (
    <Loaded query={query}>{(policy) => (
      <Page title={policy.title} note={<Link to="/policies">{t('policies')}</Link>} actions={canEdit && (
        <>
          <button onClick={() => setOpen('edit')}>{t('edit')}</button>
          <button className="primary" onClick={() => setOpen('version')}>{t('addVersion')}</button>
        </>
      )}>
        <Card>
          <Facts items={[
            [t('code'), policy.code], [t('nameBn'), policy.titleBn], [t('audience'), t(policy.audience)],
            [t('state'), t(policy.isRetired ? 'retired' : 'open')], [t('mustConfirm'), t(policy.needsConfirmation ? 'answerYes' : 'answerNo')],
          ]} />
        </Card>
        <Card title={t('versions')}>
          <div className="scroll">
            <table>
              <thead><tr>{(['number', 'policyFileName', 'validFrom', 'published', 'confirmations'] as const).map((h) => <th key={h}>{t(h)}</th>)}<td /></tr></thead>
              <tbody>
                {policy.versions.map((v) => (
                  <tr key={v.id}>
                    <td>{n(v.number)}</td><td><bdi>{v.fileName}</bdi></td><td>{date(v.effectiveFrom)}</td>
                    <td>{v.publishedAt ? `${v.publishedByName}, ${time(v.publishedAt)}` : <span className="status wait">{t('notPublished')}</span>}</td>
                    <td>{n(v.confirmed)}</td>
                    <td className="row-actions"><Link to={`/policies/${v.id}`}>{t(v.publishedAt || !canEdit ? 'openPolicy' : 'checkText')}</Link></td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </Card>
        {open === 'edit' && <PolicyDialog policy={policy} onClose={() => setOpen(undefined)} />}
        {open === 'version' && (
          <FormDialog title={t('addVersion')} submit={t('save')} onSubmit={upload.mutate} onClose={() => setOpen(undefined)} error={upload.error} busy={upload.isPending}>
            <Field label={t('policyFile')}><input name="file" type="file" required accept=".pdf,.docx,.txt" /></Field>
            <Field label={t('validFrom')}><input name="effectiveFrom" type="date" required defaultValue={today()} /></Field>
          </FormDialog>
        )}
      </Page>
    )}</Loaded>
  );
}

/** One version, as its words. The assistant links here, to the page it took its answer from. */
export function PolicyPage({ me }: { me: Me }) {
  const { t, date } = useI18n();
  const { id } = useParams();
  const cited = Number(useSearchParams()[0].get('page'));
  const message = useMessage();
  const text = useApi<PolicyText>(`/policy-versions/${id}/text`);
  const policies = useApi<PolicyRow[]>('/policies');
  const confirm = useSend(() => api.post(`/policy-versions/${id}/confirm`, {}), () => message(t('saved')));
  const publish = useSend(async () => {
    await api.post(`/policy-versions/${id}/publish`, {});
    const { canPrepare } = await api.get<{ canPrepare: boolean }>('/policies/search-state');
    // Published already, so a fault here must not look like one there. The list offers it again.
    if (canPrepare) await api.post('/policies/prepare-search', {}).catch(() => {});
  }, () => message(t('saved')));
  const place = useRef<HTMLParagraphElement>(null);
  const isShown = !!text.data && !!policies.data;
  useEffect(() => { place.current?.scrollIntoView({ block: 'center' }); }, [isShown, cited]);
  return (
    <Loaded query={text}>{(version) => <Loaded query={policies}>{(all) => {
      const policy = all.find((p) => p.id === version.policyId);
      const first = version.passages.findIndex((p) => p.page === cited);
      const isDraft = !version.publishedAt;
      return (
        <Page title={policy?.title ?? version.fileName}
          note={<><Link to="/policies">{t('policies')}</Link> · {t('version', { n: version.number })} · {t('validFrom')} {date(version.effectiveFrom)}</>}
          actions={<button onClick={() => download(`/policy-versions/${id}/file`, version.fileName)}>{t('openFile')}</button>}>
          {isDraft && <p className="notice">{t('checkTextNote')}</p>}
          <Card>
            <div className="passages">
              {version.passages.map((p, index) => (
                <div key={index}>
                  {p.page !== version.passages[index - 1]?.page && <h3>{t('page', { n: p.page })}</h3>}
                  <p ref={index === first ? place : undefined} className={p.page === cited ? 'cited' : undefined} dir="auto">{withoutRepeat(p.text, version.passages[index - 1]?.text)}</p>
                </div>
              ))}
            </div>
          </Card>
          <ErrorNote error={confirm.error ?? publish.error} />
          {isDraft && me.roles.includes('HrAdmin') && (
            <div className="decision actions end"><button className="primary" disabled={publish.isPending} onClick={() => publish.mutate(undefined)}>{t('publish')}</button></div>
          )}
          {policy?.needsConfirmation && policy.current?.id === version.id && me.employmentId && (
            <div className="decision actions end">
              {policy.isConfirmed ? <span className="status good">{t('confirmed')}</span>
                : <button className="primary" disabled={confirm.isPending} onClick={() => confirm.mutate(undefined)}>{t('confirmRead')}</button>}
            </div>
          )}
        </Page>
      );
    }}</Loaded>}</Loaded>
  );
}

/** A passage can begin with the last paragraph of the one before, for the search. Nobody wants to read it twice. */
function withoutRepeat(text: string, before = '') {
  const last = before.slice(before.lastIndexOf('\n') + 1);
  return last && text.startsWith(last + '\n') ? text.slice(last.length + 1) : text;
}
