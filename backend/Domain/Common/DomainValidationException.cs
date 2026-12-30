namespace backend.Domain.Common;

/// <summary>
/// Erro de regra de negócio cuja mensagem foi escrita por nós e pode ir para o cliente.
/// Qualquer outra exceção devolve uma mensagem genérica.
/// </summary>
public class DomainValidationException : Exception
{
    public DomainValidationException(string message) : base(message)
    {
    }
}
