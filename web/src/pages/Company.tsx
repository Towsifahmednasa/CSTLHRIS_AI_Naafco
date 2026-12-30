import { useQuery } from '@tanstack/react-query';
import { useSearchParams } from 'react-router-dom';
import { api, fileUrl, useApi, type AreaKey, type CompanyData, type CompanyHead, type CompanySetup } from '../api';
import { useI18n } from '../i18n';
import { Attach, Card, Check, ErrorNote, Facts, Field, Loaded, Page, Tabs, useSave } from '../ui';

const tabs = ['details', 'parts'] as const;
const fields: (keyof CompanyData)[] = ['name', 'nameBn', 'address', 'addressBn', 'phone', 'email', 'website', 'registrationNo', 'taxNo'];

function useLogo(id: string | null | undefined) {
  // Kept as long as the page is open: the same picture stands on every paper.
  return useQuery({ queryKey: ['logo', id], queryFn: () => fileUrl('/company/logo'), enabled: !!id, staleTime: Infinity, gcTime: Infinity }).data;
}

/** The head of a paper: logo, name and address as the administrator wrote them. */
export function Letterhead({ name, bangla }: { name: string; bangla: boolean }) {
  const head = useApi<CompanyHead>('/company').data;
  const logo = useLogo(head?.logoId);
  const info = head?.info;
  const lines = info ? [(bangla && info.addressBn) || info.address, [info.phone, info.email, info.website].filter(Boolean).join(' · ')].filter(Boolean) : [];
  return (
    <div className="letterhead">
      {logo && <img src={logo} alt="" />}
      <div><b>{(bangla && info?.nameBn) || info?.name || name}</b>{lines.map((line) => <small key={line}>{line}</small>)}</div>
    </div>
  );
}

export function CompanyPage() {
  const { t } = useI18n();
  const [params, setParams] = useSearchParams();
  const tab = tabs.find((x) => x === params.get('tab')) ?? 'details';
  const setup = useApi<CompanySetup>('/company/setup');
  return (
    <Page title={t('co.title')} note={t('co.note')}>
      <Tabs names={tabs.map((x) => [x, t(`co.tab.${x}`)])} current={tab} onChange={(next) => setParams(next === 'details' ? {} : { tab: next }, { replace: true })} />
      <Loaded query={setup}>{(s) => tab === 'details' ? <Details setup={s} /> : <Parts setup={s} />}</Loaded>
    </Page>
  );
}

function Details({ setup: s }: { setup: CompanySetup }) {
  const { t } = useI18n();
  const head = useApi<CompanyHead>('/company').data;
  const logo = useLogo(head?.logoId);
  const save = useSave((form) => api.put('/company/setup', Object.fromEntries(fields.map((f) => [f, form.get(f) || null]))));
  const upload = useSave((form) => api.post('/company/logo', form));
  const remove = useSave(() => api.remove('/company/logo'));
  return (
    <>
      <Card title={t('co.tab.details')}>
        <p className="hint">{t('co.detailsNote')}</p>
        <form onSubmit={(e) => { e.preventDefault(); save.mutate(new FormData(e.currentTarget)); }}>
          <div className="form">
            {fields.map((f) => (
              <Field key={f} label={t(`co.${f}`)}>
                {f === 'address' || f === 'addressBn' ? <textarea name={f} maxLength={500} defaultValue={s.data[f] ?? ''} lang={f === 'addressBn' ? 'bn' : undefined} />
                  : <input name={f} type={f === 'email' ? 'email' : 'text'} maxLength={f === 'phone' || f === 'registrationNo' || f === 'taxNo' ? 50 : 200} defaultValue={s.data[f] ?? ''} placeholder={f === 'name' ? s.name : f === 'website' ? 'https://' : undefined} lang={f === 'nameBn' ? 'bn' : undefined} />}
              </Field>
            ))}
          </div>
          <ErrorNote error={save.error} />
          <div className="actions end"><button className="primary" disabled={save.isPending}>{t('save')}</button></div>
        </form>
      </Card>
      <Card title={t('co.logo')} actions={<>
        {head?.logoId && <button disabled={remove.isPending} onClick={() => remove.mutate(new FormData())}>{t('remove')}</button>}
        <Attach text={t('co.chooseLogo')} accept=".jpg,.jpeg,.png" busy={upload.isPending} onFile={(file) => { const form = new FormData(); form.append('file', file); upload.mutate(form); }} />
      </>}>
        <ErrorNote error={upload.error ?? remove.error} />
        {logo ? <img className="logo" src={logo} alt={t('co.logo')} /> : <p className="empty">{t('co.noLogo')}</p>}
      </Card>
      <Card title={t('co.installation')}>
        <Facts items={[[t('company'), <code>{s.code}</code>], [t('co.timeZone'), s.timeZone], [t('co.programAddress'), s.address]]} />
        <p className="hint">{t('co.installationNote')}</p>
      </Card>
    </>
  );
}

function Parts({ setup: s }: { setup: CompanySetup }) {
  const { t } = useI18n();
  const save = useSave((form) => api.put('/company/areas', { off: s.canBeOff.filter((a) => !form.has(a)) }));
  return (
    <Card title={t('co.tab.parts')}>
      <p className="hint">{t('co.partsNote')}</p>
      <form onSubmit={(e) => { e.preventDefault(); save.mutate(new FormData(e.currentTarget)); }}>
        <div className="form">{s.canBeOff.map((a: AreaKey) => <Check key={a} name={a} on={!s.off.includes(a)}>{t(`area.${a}`)}</Check>)}</div>
        <ErrorNote error={save.error} />
        <div className="actions end"><button className="primary" disabled={save.isPending}>{t('save')}</button></div>
      </form>
    </Card>
  );
}
