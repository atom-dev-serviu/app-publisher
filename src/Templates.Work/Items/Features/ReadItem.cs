using System.Runtime.CompilerServices;
using LanguageExt;
using Templates.Spaces.Definitions;
using VSlices.Monads;
using VSlices.Work;
using VSlices.Work.Algebra;

namespace Templates.Work.Items.Features;

public sealed class ReadItem :
    Feature<ReadItem, ReadItem.Algebra, ReadItem.Request, ReadItem.Response>
{
    public interface Algebra : HasPointReader<Item, ItemId>;

    public sealed record Request(ItemId Id);

    public sealed record Response
    {
        private Response(Item item) => Item = item;
        public Item Item { get; }
    }

    [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
    private static extern Response NewResponse(Item item);

    public static Eff<Algebra, Response> Get(Request request) =>
        from alg in runtime<Algebra>()
        from item in alg.Reader.Read(request.Id)
        select NewResponse(item);
}
