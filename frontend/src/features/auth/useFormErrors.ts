import { useState } from 'react';
import { ApiError, errorMessage } from '../../services/api/errors';

/** Erros de formulário: por campo (da validação local ou da API) e um erro geral. */
export function useFormErrors<Field extends string>() {
  const [fields, setFields] = useState<Partial<Record<Field, string>>>({});
  const [general, setGeneral] = useState<string | null>(null);

  function fromApi(error: unknown, known: readonly Field[]) {
    if (error instanceof ApiError) {
      const byField = error.fieldErrors;
      const matched = Object.fromEntries(known.filter((f) => byField[f]).map((f) => [f, byField[f]])) as Partial<Record<Field, string>>;
      setFields(matched);
      setGeneral(Object.keys(matched).length === 0 ? error.message : null);
    } else {
      setFields({});
      setGeneral(errorMessage(error));
    }
  }

  function reset() {
    setFields({});
    setGeneral(null);
  }

  return { fields, general, setFields, setGeneral, fromApi, reset };
}
