namespace ContextEncDec;

/// <summary>
/// 型に、モデルの作り方を結び付ける。主に、コードを生成する側が使う。手書きのモデルでは要らない。
/// </summary>
/// <typeparam name="TSelf">縮める型。自分自身を指定する。</typeparam>
public interface IContextEncDec<TSelf> where TSelf : IContextEncDec<TSelf>
{
    /// <summary>モデルを作る。学習の状態を持つので、呼ぶたびに新しいモデルを返す。</summary>
    /// <param name="parents">先に書いた親の番号表。</param>
    static abstract ContextModel<TSelf> CreateContextModel(IContextKeys parents);
}
