namespace LikeEdit.Syntax;

internal static class Words
{
    private const string C = "auto break case const continue default do else enum extern for goto if inline register restrict return sizeof static struct switch typedef union volatile while _Alignas _Alignof _Atomic _Generic _Noreturn _Static_assert _Thread_local";
    private const string Cpp = "alignas alignof and and_eq asm bitand bitor catch class compl concept consteval constexpr constinit const_cast co_await co_return co_yield decltype delete dynamic_cast explicit export false final friend module import mutable namespace new noexcept not not_eq nullptr operator or or_eq override private protected public reinterpret_cast requires static_assert static_cast template this thread_local throw true try typeid typename using virtual xor xor_eq";
    private const string JavaScript = "as async await break case catch class const continue debugger default delete do else export extends false finally for from function get if import in instanceof let new null of return set static super switch this throw true try typeof undefined var void while with yield";

    public static string Keywords(SyntaxLanguage language) => language switch
    {
        SyntaxLanguage.C => C,
        SyntaxLanguage.Cpp => C + " " + Cpp,
        SyntaxLanguage.CSharp => "abstract add alias and as ascending async await base break by case catch checked class const continue default delegate descending do else enum equals event explicit extern false file finally fixed for foreach from get global goto group if implicit in init interface internal into is join let lock namespace nameof new not null on operator or orderby out override params partial private protected public readonly record ref remove required return scoped sealed select set sizeof stackalloc static struct switch this throw true try typeof unchecked unsafe using value virtual when where while with yield",
        SyntaxLanguage.Python => "and as assert async await break case class continue def del elif else except False finally for from global if import in is lambda match nonlocal not or pass raise return True try type while with yield None",
        SyntaxLanguage.JavaScript => JavaScript,
        SyntaxLanguage.TypeScript => JavaScript + " abstract asserts declare enum implements infer interface is keyof namespace never override private protected public readonly require satisfies type unique unknown",
        SyntaxLanguage.Json => "true false null",
        SyntaxLanguage.Shell => "if then else elif fi case esac for while until do done in function select time coproc export local readonly declare typeset unset return break continue exit source shift trap exec test true false",
        SyntaxLanguage.Css => "important inherit initial unset revert auto none all and not only from to",
        SyntaxLanguage.Rust => "as async await break const continue crate dyn else enum extern false fn for if impl in let loop match mod move mut pub ref return self Self static struct super trait true type unsafe use where while union macro_rules",
        SyntaxLanguage.Go => "break case chan const continue default defer else fallthrough for func go goto if import interface map package range return select struct switch type var true false nil iota",
        SyntaxLanguage.Java => "abstract assert break case catch class const continue default do else enum exports extends final finally for if implements import instanceof interface module native new null open opens package permits private protected provides public record requires return sealed static strictfp super switch synchronized this throw throws to transient transitive true false try uses var volatile when while with yield",
        SyntaxLanguage.Sql => "select from where join left right inner outer full cross on as insert into update delete create table alter drop truncate group by order having distinct limit offset fetch next rows only null not and or between like ilike in is exists primary key foreign references values set union all except intersect case when then else end asc desc count sum avg min max cast coalesce begin commit rollback transaction view index unique constraint default check with recursive over partition window returning top nulls first last grant revoke cascade if procedure function trigger declare execute using replace database schema",
        SyntaxLanguage.PowerShell => "begin break catch class clean continue data define do dynamicparam else elseif end enum exit filter finally for foreach from function if in parallel param process return sequence switch throw trap try until using var while workflow true false null",
        SyntaxLanguage.Yaml => "true false null True False Null TRUE FALSE NULL yes no on off",
        SyntaxLanguage.Ini => "true false yes no on off",
        _ => ""
    };

    public static string Types(SyntaxLanguage language) => language switch
    {
        SyntaxLanguage.C or SyntaxLanguage.Cpp => "bool char char8_t char16_t char32_t double float int long short signed unsigned void wchar_t _Bool size_t ssize_t ptrdiff_t intptr_t uintptr_t uint8_t uint16_t uint32_t uint64_t int8_t int16_t int32_t int64_t FILE HANDLE DWORD WORD BYTE WCHAR LPVOID string wstring string_view vector map set array optional unique_ptr shared_ptr",
        SyntaxLanguage.CSharp => "bool byte char decimal double dynamic float int long nint nuint object sbyte short string uint ulong ushort var void Boolean Byte Char Decimal Double Int16 Int32 Int64 Object SByte Single String UInt16 UInt32 UInt64 DateTime Guid Task ValueTask IEnumerable IEnumerator IList ICollection IDictionary List Dictionary HashSet Span ReadOnlySpan CancellationToken Exception",
        SyntaxLanguage.Python => "int float complex bool str bytes bytearray list tuple set frozenset dict object type range slice memoryview Exception ValueError TypeError RuntimeError",
        SyntaxLanguage.TypeScript => "any bigint boolean number object string symbol void Array Promise Record Pick Omit Partial Required Readonly Map Set",
        SyntaxLanguage.JavaScript => "Array BigInt Boolean Date Error Function Map Number Object Promise RegExp Set String Symbol WeakMap WeakSet",
        SyntaxLanguage.Rust => "bool char str String i8 i16 i32 i64 i128 isize u8 u16 u32 u64 u128 usize f32 f64 Vec Option Result Box Some None Ok Err",
        SyntaxLanguage.Go => "bool byte complex64 complex128 error float32 float64 int int8 int16 int32 int64 rune string uint uint8 uint16 uint32 uint64 uintptr any comparable",
        SyntaxLanguage.Java => "boolean byte char double float int long short void String Object Integer Boolean Long Double Float Character Byte Short Exception List Map Set Optional",
        SyntaxLanguage.Sql => "bigint binary bit boolean char date datetime decimal double float int integer interval json money nchar numeric nvarchar real serial smallint text time timestamp tinyint uuid varbinary varchar",
        _ => ""
    };
}
