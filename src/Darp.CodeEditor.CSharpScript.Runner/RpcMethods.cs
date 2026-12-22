using System.Buffers;
using Nerdbank.MessagePack;
using PolyType;
using PolyType.Abstractions;

namespace Darp.CodeEditor.CSharpScript.Runner;

/// <summary>The methods of a bridge interface, by name, from its shape.</summary>
internal static class RpcMethods<T>
    where T : IShapeable<T>
{
    public static readonly IReadOnlyDictionary<string, RpcMethod> ByName = T.GetTypeShape()
        .Methods.Select(m => (RpcMethod)m.Accept(RpcMethod.Builder)!)
        .ToDictionary(m => m.Name);
}

/// <summary>
/// A bridge method, by its shape: how a call writes its arguments and reads its result, and how the other side reads
/// the arguments and invokes it. The arguments are a MessagePack array, without the token: the side that answers passes
/// its own.
/// </summary>
internal abstract class RpcMethod
{
    internal static readonly TypeShapeVisitor Builder = new MethodBuilder();

    private static readonly MessagePackSerializer s_serializer = SessionWire.Serializer;

    private readonly IMethodShape _shape;

    private RpcMethod(IMethodShape shape) => _shape = shape;

    public string Name => _shape.Name;

    /// <summary>Whether the method returns a stream, whose items are sent before the call's answer.</summary>
    public abstract bool IsStream { get; }

    /// <summary>Writes a proxy's arguments, which come without the token.</summary>
    public ReadOnlyMemory<byte> WriteArguments(object?[] arguments)
    {
        var buffer = new ArrayBufferWriter<byte>();
        var writer = new MessagePackWriter(buffer);
        writer.WriteArrayHeader(arguments.Length);
        int next = 0;
        foreach (IParameterShape parameter in _shape.Parameters.Where(p => !IsToken(p.ParameterType)))
            s_serializer.SerializeObject(ref writer, arguments[next++], parameter.ParameterType);
        writer.Flush();
        return buffer.WrittenMemory;
    }

    public TResult ReadResult<TResult>(ReadOnlyMemory<byte> payload) =>
        s_serializer.Deserialize(payload, (ITypeShape<TResult>)_shape.ReturnType)!;

    /// <summary>Reads the first of a stream's items in <paramref name="items"/>, and leaves the ones after it.</summary>
    public TItem ReadItem<TItem>(ref ReadOnlyMemory<byte> items)
    {
        var reader = new MessagePackReader(items);
        var shape = (ITypeShape<TItem>)((IEnumerableTypeShape)_shape.ReturnType).ElementType;
        TItem item = s_serializer.Deserialize(ref reader, shape)!;
        items = items[(int)reader.Consumed..];
        return item;
    }

    /// <summary>
    /// Invokes the method on <paramref name="target"/>, and writes its result. A stream's items go to
    /// <paramref name="items"/>, and its result is empty.
    /// </summary>
    public abstract ValueTask<ReadOnlyMemory<byte>> InvokeAsync(
        object target,
        ReadOnlyMemory<byte> arguments,
        RpcItemWriter? items,
        CancellationToken cancellationToken
    );

    private static bool IsToken(ITypeShape type) => type.Type == typeof(CancellationToken);

    private delegate void ArgumentReader<TArguments>(
        ref TArguments arguments,
        ref MessagePackReader reader,
        CancellationToken cancellationToken
    );

    /// <summary>Sends the stream that a method returned.</summary>
    private delegate Task ItemSender<TResult>(TResult stream, RpcItemWriter items, CancellationToken cancellationToken);

    private sealed class Method<TTarget, TArguments, TResult> : RpcMethod
    {
        private readonly IMethodShape<TTarget, TArguments, TResult> _method;
        private readonly MethodInvoker<TTarget?, TArguments, TResult> _invoke;
        private readonly Func<TArguments> _createArguments;
        private readonly ArgumentReader<TArguments>[] _parameters;
        private readonly ItemSender<TResult>? _sendItems;
        private readonly int _arity;

        public Method(
            IMethodShape<TTarget, TArguments, TResult> method,
            ArgumentReader<TArguments>[] parameters,
            ItemSender<TResult>? sendItems
        )
            : base(method)
        {
            _method = method;
            _invoke = method.GetMethodInvoker();
            _createArguments = method.GetArgumentStateConstructor();
            _parameters = parameters;
            _sendItems = sendItems;
            _arity = method.Parameters.Count(p => !IsToken(p.ParameterType));
        }

        public override bool IsStream => _sendItems is not null;

        public override async ValueTask<ReadOnlyMemory<byte>> InvokeAsync(
            object target,
            ReadOnlyMemory<byte> arguments,
            RpcItemWriter? items,
            CancellationToken cancellationToken
        )
        {
            TArguments state = ReadArguments(arguments, cancellationToken);
            TTarget? instance = (TTarget)target;
            TResult result = await _invoke(ref instance, ref state).ConfigureAwait(false);
            if (_sendItems is not null && items is not null)
            {
                if (result is null)
                    throw new InvalidOperationException($"{Name} returned null instead of a stream.");
                await _sendItems(result, items, cancellationToken).ConfigureAwait(false);
                return default;
            }
            // The token is the method's alone: a result it returned is sent, even after a cancellation.
            return _method.IsVoidLike ? default : WriteResult(result);
        }

        private TArguments ReadArguments(ReadOnlyMemory<byte> arguments, CancellationToken cancellationToken)
        {
            TArguments state = _createArguments();
            var reader = new MessagePackReader(arguments);
            int count = reader.ReadArrayHeader();
            if (count != _arity)
                throw new MissingMethodException($"The other side has no method {Name} with {count} arguments.");
            foreach (ArgumentReader<TArguments> parameter in _parameters)
                parameter(ref state, ref reader, cancellationToken);
            return state;
        }

        private ReadOnlyMemory<byte> WriteResult(TResult result)
        {
            var buffer = new ArrayBufferWriter<byte>();
            var writer = new MessagePackWriter(buffer);
            s_serializer.Serialize(ref writer, result, _method.ReturnType);
            writer.Flush();
            return buffer.WrittenMemory;
        }
    }

    /// <summary>Builds a method from its shape, with a reader for each parameter.</summary>
    private sealed class MethodBuilder : TypeShapeVisitor
    {
        public override object? VisitMethod<TTarget, TArguments, TResult>(
            IMethodShape<TTarget, TArguments, TResult> method,
            object? state = null
        ) =>
            new Method<TTarget, TArguments, TResult>(
                method,
                [.. method.Parameters.Select(p => (ArgumentReader<TArguments>)p.Accept(this)!)],
                // The return type of a method that returns a task is the task's result, which can't stream.
                method is { IsAsync: false, ReturnType: IEnumerableTypeShape { IsAsyncEnumerable: true } }
                    ? (ItemSender<TResult>)method.ReturnType.Accept(this)!
                    : null
            );

        public override object? VisitEnumerable<TEnumerable, TElement>(
            IEnumerableTypeShape<TEnumerable, TElement> stream,
            object? state = null
        )
        {
            ITypeShape<TElement> item = stream.ElementType;
            return new ItemSender<TEnumerable>(
                (items, writer, token) => writer.SendAsync((IAsyncEnumerable<TElement>)items!, item, token)
            );
        }

        public override object? VisitParameter<TArguments, TParameter>(
            IParameterShape<TArguments, TParameter> parameter,
            object? state = null
        )
        {
            Setter<TArguments, TParameter> set = parameter.GetSetter();
            ITypeShape<TParameter> type = parameter.ParameterType;
            if (IsToken(type))
                return new ArgumentReader<TArguments>(
                    (ref arguments, ref _, token) => set(ref arguments, (TParameter)(object)token)
                );
            return new ArgumentReader<TArguments>(
                (ref arguments, ref reader, _) => set(ref arguments, s_serializer.Deserialize(ref reader, type)!)
            );
        }
    }
}
