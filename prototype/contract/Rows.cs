using ContextEncDec; using Seamless.Database;
namespace Demo { internal static partial class DatabaseGenerator; }
namespace Demo.Tables
{
    // 利用者が書く宣言
    public partial record struct Customer { [Key] public partial string code { get; init; } public partial string name { get; init; } }
    public partial record struct Order { [Key] public partial int id { get; init; } [ForeignKey<Customer>] public partial string customer { get; init; } public partial int amount { get; init; } }

    // ここから下が、生成器が *.g.cs に足す部分のつもり(手で書いた)
    public partial record struct Customer : IContextEncDec<Customer>, IKeyOrder<Customer, Demo.Keys.Customer>
    {
        static ContextModel<Customer> IContextEncDec<Customer>.CreateContextModel(IContextKeys parents) => new Demo.Contexts.CustomerContext();
        static int IKeyOrder<Customer, Demo.Keys.Customer>.Compare(Demo.Keys.Customer a, Demo.Keys.Customer b) => string.CompareOrdinal(a.code, b.code);
        static Customer IKeyOrder<Customer, Demo.Keys.Customer>.Probe(Demo.Keys.Customer key) => new(key, null!);
    }
    public partial record struct Order : IContextEncDec<Order>, IKeyOrder<Order, Demo.Keys.Order>
    {
        static ContextModel<Order> IContextEncDec<Order>.CreateContextModel(IContextKeys parents) => new Demo.Contexts.OrderContext(parents.Of<Demo.Keys.Customer>());
        static int IKeyOrder<Order, Demo.Keys.Order>.Compare(Demo.Keys.Order a, Demo.Keys.Order b) => a.id.CompareTo(b.id);
        static Order IKeyOrder<Order, Demo.Keys.Order>.Probe(Demo.Keys.Order key) => new(key, null!, 0);
    }
}
namespace Demo.Contexts
{
    using Demo.Tables;
        public sealed class CustomerContext : ContextModel<Customer>
        {
            readonly TextModel _code, _name; public CustomerContext() { _code = Text(); _name = Text(); }
            public override Customer Code<TC>(ref TC c, Customer v) { var code = _code.Code(ref c, v.code); var name = _name.Code(ref c, v.name); return TC.IsDecoding ? new(Demo.Keys.Customer.Create(code), name) : v; }
        }
        public sealed class OrderContext : ContextModel<Order>
        {
            readonly IntModel _id, _amount; readonly ReferenceModel<Demo.Keys.Customer> _customer; readonly Kept<int> _last;
            public OrderContext(IKeyNumbers<Demo.Keys.Customer> customers) { _id = Integer(); _amount = Integer(); _customer = Reference(customers, NumberStyle.Frequent); _last = Keep(0); }
            public override Order Code<TC>(ref TC c, Order v)
            {
                int id = _last.Value + (int)_id.CodeSigned(ref c, (long)v.id - _last.Value); _last.Value = id;
                var customer = _customer.Code(ref c, TC.IsDecoding ? default : Demo.Keys.Customer.Create(v.customer)); int amount = (int)_amount.CodeSigned(ref c, v.amount);
                return TC.IsDecoding ? new(Demo.Keys.Order.Create(id), customer.code, amount) : v;
            }
        }
}
