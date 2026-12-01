import { Spinner } from './Spinner';

export function FullPageLoader() {
  return (
    <div style={{ display: 'grid', placeItems: 'center', minHeight: '100dvh', color: 'var(--text-muted)' }}>
      <Spinner size={28} label="Carregando" />
    </div>
  );
}
