import { useState } from 'react';
import { api, useApi, type OwnField, type OwnFieldType, type OwnValue } from '../api';
import { useI18n } from '../i18n';
import { Card, Check, Facts, Field, FormDialog, Loaded, Page, useSave } from '../ui';

const types: OwnFieldType[] = ['Text', 'Number', 'Date', 'YesNo', 'Choice'];

export function CustomFields() {
  const { t, n, language } = useI18n();
  const fields = useApi<OwnField[]>('/custom-fields');
  const [editing, setEditing] = useState<OwnField | 'new'>();
  return (
    <Page title={t('cf.title')} note={t('cf.note')} actions={<button className="primary" onClick={() => setEditing('new')}>{t('cf.add')}</button>}>
      <Card>
        <p className="hint">{t('cf.where')}</p>
        <Loaded query={fields}>{(list) => list.length === 0 ? <p className="empty">{t('listEmpty')}</p> : (
          <div className="scroll"><table>
            <thead><tr>{(['name', 'code', 'cf.type', 'cf.whoSees', 'cf.used', 'state'] as const).map((h) => <th key={h}>{t(h)}</th>)}</tr></thead>
            <tbody>{list.map((f) => (
              <tr key={f.id}><td><button className="link" onClick={() => setEditing(f)}>{(language === 'bn' && f.data.nameBn) || f.data.name}</button>{f.data.isRequired && <small> {t('required')}</small>}</td><td><bdi>{f.code}</bdi></td><td>{t(`cf.type.${f.data.type}`)}</td>
                <td>{t(f.data.showsToPerson ? 'cf.hrAndPerson' : 'cf.hrOnly')}</td><td>{n(f.used)}</td><td><span className={`status ${f.data.isActive ? 'good' : ''}`}>{t(f.data.isActive ? 'open' : 'closed')}</span></td></tr>
            ))}</tbody>
          </table></div>
        )}</Loaded>
      </Card>
      {editing && <FieldDialog field={editing === 'new' ? undefined : editing} next={(fields.data?.length ?? 0) + 1} onClose={() => setEditing(undefined)} />}
    </Page>
  );
}

function FieldDialog({ field, next, onClose }: { field?: OwnField; next: number; onClose: () => void }) {
  const { t } = useI18n();
  const d = field?.data;
  const [type, setType] = useState<OwnFieldType>(d?.type ?? 'Text');
  const save = useSave((form) => {
    // One entry in each line: code | name | name in Bangla.
    const options = type !== 'Choice' ? null : String(form.get('options')).split('\n').map((l) => l.split('|').map((x) => x.trim())).filter(([code]) => code).map(([code, name, nameBn]) => ({ code, name: name || code, nameBn: nameBn || null }));
    const data = { name: form.get('name'), nameBn: form.get('nameBn') || null, type, options, isRequired: form.has('isRequired'), showsToPerson: form.has('showsToPerson'), order: Number(form.get('order')), isActive: !field || form.has('isActive') };
    return field ? api.put(`/custom-fields/${field.id}`, data) : api.post('/custom-fields', { code: form.get('code'), data });
  }, onClose);
  return (
    <FormDialog title={d?.name ?? t('cf.add')} submit={t('save')} onClose={onClose} error={save.error} busy={save.isPending} onSubmit={(form) => save.mutate(form)}>
      <Field label={t('nameEn')}><input name="name" required maxLength={100} defaultValue={d?.name} /></Field>
      <Field label={t('nameBn')}><input name="nameBn" maxLength={100} lang="bn" defaultValue={d?.nameBn ?? ''} /></Field>
      {!field && <Field label={t('code')}><input name="code" required maxLength={40} /></Field>}
      <Field label={t('cf.type')}><select value={type} disabled={!!field?.used} onChange={(e) => setType(e.target.value as OwnFieldType)}>{types.map((x) => <option key={x} value={x}>{t(`cf.type.${x}`)}</option>)}</select></Field>
      <Field label={t('cf.order')}><input name="order" type="number" min={0} max={999} required defaultValue={d?.order ?? next} /></Field>
      {type === 'Choice' && <div className="wide"><Field label={t('cf.options')}><textarea name="options" required placeholder={'A | Cotton | সুতি'} defaultValue={d?.options?.map((o) => [o.code, o.name, o.nameBn].filter(Boolean).join(' | ')).join('\n')} /></Field></div>}
      <Check name="isRequired" on={d?.isRequired}>{t('required')}</Check>
      <Check name="showsToPerson" on={d?.showsToPerson ?? true}>{t('cf.showsToPerson')}</Check>
      {field && <Check name="isActive" on={d!.isActive}>{t('open')}</Check>}
    </FormDialog>
  );
}

/** What the company has added to the page of an employee. Nothing is shown when it has added nothing. */
export function OwnFields({ id, canEdit }: { id: string; canEdit: boolean }) {
  const { t, date } = useI18n();
  const values = useApi<OwnValue[]>(`/employees/${id}/custom`);
  const [editing, setEditing] = useState(false);
  const save = useSave((form) => api.put(`/employees/${id}/custom`, Object.fromEntries(values.data!.map((v) => [v.code, form.get(v.code) || null]))), () => setEditing(false));
  const show = (v: OwnValue) => v.value && (v.type === 'Date' ? date(v.value) : v.type === 'YesNo' ? t(v.value === 'true' ? 'yes' : 'no') : v.type === 'Choice' ? v.options.find((o) => o.code === v.value)?.name ?? v.value : v.value);
  if (!values.data?.length) return null;
  return (
    <Card title={t('cf.more')} actions={canEdit && <button onClick={() => setEditing(true)}>{t('edit')}</button>}>
      <Facts items={values.data.map((v) => [v.name, show(v)])} />
      {editing && (
        <FormDialog title={t('cf.more')} submit={t('save')} onClose={() => setEditing(false)} error={save.error} busy={save.isPending} onSubmit={(form) => save.mutate(form)}>
          {values.data.map((v) => (
            <Field key={v.id} label={v.name}>
              {v.type === 'Choice' || v.type === 'YesNo' ? (
                <select name={v.code} required={v.isRequired} defaultValue={v.value ?? ''}><option value="">–</option>{(v.type === 'YesNo' ? [{ code: 'true', name: t('yes') }, { code: 'false', name: t('no') }] : v.options).map((o) => <option key={o.code} value={o.code}>{o.name}</option>)}</select>
              ) : <input name={v.code} required={v.isRequired} type={v.type === 'Date' ? 'date' : v.type === 'Number' ? 'number' : 'text'} step="any" maxLength={1000} defaultValue={v.value ?? ''} />}
            </Field>
          ))}
        </FormDialog>
      )}
    </Card>
  );
}
