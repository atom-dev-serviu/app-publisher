using System.Runtime.CompilerServices;
using LanguageExt;
using Templates.Spaces.Definitions;
using VSlices.Monads;
using VSlices.Spaces;
using VSlices.Work;
using VSlices.Work.Algebra;

namespace Templates.Work.Items.Features;

public sealed class UpdateItem :
    Feature<UpdateItem, UpdateItem.Algebra, UpdateItem.Request, UpdateItem.Response>
{
    public interface Algebra : HasPointReader<Item, ItemId>, HasPointWriter<Item>;

    public sealed record Request(ItemId Id, ItemName Name);

    public sealed record Response
    {
        private Response(Item item) => Item = item;
        public Item Item { get; }
    }

    [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
    private static extern Response NewResponse(Item item);

    public static Eff<Algebra, Response> Get(Request request) =>
        from alg in runtime<Algebra>()
        from current in alg.Reader.Read(request.Id)
        from evolved in liftEff(() => current.Update(state => state with { Name = request.Name }))
        from _ in alg.Writer.Write(evolved)
        select NewResponse(evolved);
}
