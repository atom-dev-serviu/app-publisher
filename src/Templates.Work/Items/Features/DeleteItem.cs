using System.Runtime.CompilerServices;
using LanguageExt;
using Templates.Spaces.Definitions;
using VSlices.Monads;
using VSlices.Work;
using VSlices.Work.Algebra;

namespace Templates.Work.Items.Features;

public sealed class DeleteItem :
    Feature<DeleteItem, DeleteItem.Algebra, DeleteItem.Request, DeleteItem.Response>
{
    public interface Algebra : HasPointRemover<Item, ItemId>;

    public sealed record Request(ItemId Id);

    public sealed record Response
    {
        private Response(ItemId id) => Id = id;
        public ItemId Id { get; }
    }

    [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
    private static extern Response NewResponse(ItemId id);

    public static Eff<Algebra, Response> Get(Request request) =>
        from alg in runtime<Algebra>()
        from _ in alg.Remover.Remove(request.Id)
        select NewResponse(request.Id);
}
