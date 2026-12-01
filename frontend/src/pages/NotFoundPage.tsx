import { Link } from 'react-router-dom';
import { AuthLayout } from '../layouts/AuthLayout';

export function NotFoundPage() {
  return (
    <AuthLayout title="Página não encontrada" subtitle="O endereço pode ter mudado ou estar incompleto.">
      <Link to="/">Voltar para o início</Link>
    </AuthLayout>
  );
}
