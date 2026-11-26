using System.Runtime.CompilerServices;
using LanguageExt;
using LanguageExt.Common;
using Templates.Spaces.Definitions;
using VSlices.Monads;
using VSlices.Work;
using VSlices.Work.Algebra;

namespace Templates.Work.Items.Features;

public sealed class CreateItem :
    Feature<CreateItem, CreateItem.Algebra, CreateItem.Request, CreateItem.Response>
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
        from item in liftEff(() => Item.Transform(new(request.Id, request.Name)))
        from alg in runtime<Algebra>()
        from existing in alg.Reader.ReadOrDefault(item.Id).Run().As()
        from newTicket in existing.Match<Eff<Algebra, Response>>(
            Some: _ => Error.New("item_already_exists"),
            None: () => Eff<Algebra, Response>.LiftIO(algebra =>
                        algebra.Writer.Write(item).Map(_ => NewResponse(item))))
        select newTicket;
            
}
