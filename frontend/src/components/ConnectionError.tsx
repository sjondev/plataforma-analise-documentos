import { errorMessage } from '../services/api/errors';
import { NetworkError } from '../services/api/errors';
import { AuthLayout } from '../layouts/AuthLayout';
import { Button } from './Button';

/** Tela quando não dá para saber se a pessoa está logada (servidor fora do ar ou sem internet). */
export function ConnectionError({ onRetry }: { onRetry: () => void }) {
  return (
    <AuthLayout title="Não foi possível conectar" subtitle={errorMessage(new NetworkError())}>
      <Button onClick={onRetry}>Tentar de novo</Button>
    </AuthLayout>
  );
}
