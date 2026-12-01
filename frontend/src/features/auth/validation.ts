// As mesmas regras da API, para avisar antes de enviar. A API continua sendo a fonte da verdade.
export const MIN_PASSWORD = 10;

export function validateEmail(value: string): string | undefined {
  if (!value.trim()) return 'Informe o e-mail.';
  if (!/^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(value.trim())) return 'Informe um e-mail válido.';
  return undefined;
}

export function validatePassword(value: string): string | undefined {
  if (!value) return 'Informe a senha.';
  if (value.length < MIN_PASSWORD) return `A senha precisa ter pelo menos ${MIN_PASSWORD} caracteres.`;
  if (value.length > 128) return 'A senha pode ter no máximo 128 caracteres.';
  return undefined;
}

export function validateName(value: string): string | undefined {
  if (!value.trim()) return 'Informe seu nome.';
  if (value.trim().length > 100) return 'O nome pode ter no máximo 100 caracteres.';
  return undefined;
}

/** Força da senha só como dica visual (0 a 3). */
export function passwordStrength(value: string): 0 | 1 | 2 | 3 {
  if (value.length < MIN_PASSWORD) return 0;
  const variety = [/[a-z]/, /[A-Z]/, /\d/, /[^A-Za-z0-9]/].filter((r) => r.test(value)).length;
  if (value.length >= 16 || variety >= 3) return 3;
  if (variety >= 2) return 2;
  return 1;
}
