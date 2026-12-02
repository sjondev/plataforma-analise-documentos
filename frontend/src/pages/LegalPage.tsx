import { Link } from 'react-router-dom';
import { AuthLayout } from '../layouts/AuthLayout';
import { Alert } from '../components/Alert';
import styles from './forms.module.css';

// Textos-modelo. Antes de publicar, precisam ser revisados por um advogado e
// completados com o nome, CNPJ e contato do controlador (ver docs/pendencias.md).
const review = (
  <Alert tone="warning" title="Texto-modelo">
    Este texto ainda não passou por revisão jurídica e será completado antes da publicação.
  </Alert>
);

const footer = (
  <>
    <Link to="/termos">Termos de uso</Link> · <Link to="/privacidade">Privacidade</Link> · <Link to="/">Voltar</Link>
  </>
);

export function TermsPage() {
  return (
    <AuthLayout title="Termos de uso" footer={footer}>
      <div className={styles.legal}>
        {review}
        <h2>1. O serviço</h2>
        <p>
          A plataforma organiza, lê em voz alta e analisa documentos PDF enviados por você, com ajuda de inteligência artificial. As
          respostas da IA podem conter erros: confira sempre a página de origem citada.
        </p>
        <h2>2. Sua conta</h2>
        <p>
          Você é responsável pela sua senha e por tudo o que é feito com a sua conta. Você pode encerrar a conta a qualquer momento em
          Conta, Excluir conta.
        </p>
        <h2>3. Seus documentos</h2>
        <p>
          Os documentos continuam sendo seus. Envie apenas arquivos que você tem direito de usar. Não use o serviço para conteúdo ilegal.
        </p>
        <h2>4. Limites de uso</h2>
        <p>
          Há limites de tamanho de arquivo, de requisições e de gasto mensal com IA por pessoa, para manter o serviço estável. Quando um
          limite é atingido, a tela avisa.
        </p>
        <h2>5. Mudanças</h2>
        <p>Se estes termos mudarem, avisaremos na plataforma antes de a mudança valer.</p>
      </div>
    </AuthLayout>
  );
}

export function PrivacyPage() {
  return (
    <AuthLayout title="Política de privacidade" footer={footer}>
      <div className={styles.legal}>
        {review}
        <h2>O que guardamos</h2>
        <ul>
          <li>Nome, e-mail e a senha (só em forma de hash, nunca a senha em si).</li>
          <li>Os PDFs que você envia, o texto extraído das páginas e as descrições de imagens e gráficos.</li>
          <li>O que você cria: pastas, etiquetas, marcadores, destaques, análises, conversas, flashcards e questionários.</li>
          <li>Sessões abertas (data e navegador) e um registro de atividades da conta, para segurança.</li>
          <li>
            O aceite do termo do modo sigiloso (versão, data e navegador ou aparelho). Documentos abertos no modo sigiloso não são enviados
            nem guardados.
          </li>
          <li>O uso de IA (quantidade de texto processado e custo), para aplicar o limite mensal.</li>
        </ul>
        <h2>Com quem compartilhamos</h2>
        <p>
          Para gerar análises, respostas e resumos, trechos dos seus documentos são enviados ao provedor de IA configurado (Anthropic ou
          OpenAI). Não vendemos seus dados e não os usamos para publicidade.
        </p>
        <h2>Por quanto tempo</h2>
        <ul>
          <li>Documentos e conteúdo de estudo: enquanto a conta existir.</li>
          <li>Registro de atividades: 180 dias.</li>
          <li>Sessões encerradas ou expiradas: 30 dias.</li>
          <li>Histórico de uso de IA: cerca de 13 meses.</li>
          <li>Contas que nunca confirmaram o e-mail: 7 dias.</li>
          <li>Cópias de segurança (backup): até 14 dias. Uma conta excluída some delas nesse prazo.</li>
        </ul>
        <h2>Seus direitos (LGPD)</h2>
        <p>
          Em Conta, Seus dados, você pode baixar uma cópia de tudo (acesso e portabilidade) e excluir a conta. A exclusão apaga a conta, os
          documentos, os arquivos guardados e o índice de busca. Para corrigir seu nome ou tirar dúvidas, fale com o responsável pelo
          tratamento dos dados.
        </p>
      </div>
    </AuthLayout>
  );
}
