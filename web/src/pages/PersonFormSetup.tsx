import { useState } from 'react';
import { api, type PersonForm } from '../api';
import { useI18n } from '../i18n';
import { ErrorNote, Loaded, Page, useSave } from '../ui';
import { FieldUses, usePersonForm } from './PersonFields';

export function PersonFormSetup() {
  const { t } = useI18n();
  const form = usePersonForm();
  const [changed, setChanged] = useState<PersonForm>();
  const save = useSave(() => api.put('/person-form', changed), () => setChanged(undefined));
  return (
    <Page title={t('pf.setup')} note={t('pf.setupNote')}>
      <p className="notice">{t('pf.privacy')}</p>
      <Loaded query={form}>{(uses) => <FieldUses uses={changed ?? uses} onChange={setChanged} />}</Loaded>
      <div className="save-bar"><ErrorNote error={save.error} /><button className="primary" disabled={!changed || save.isPending} onClick={() => save.mutate(new FormData())}>{t('save')}</button></div>
    </Page>
  );
}
