# Извлечь из HelpCatalog.cs (массив Ru) главы в вид docx2txt.pl: «# Заголовок», абзацы, «См. также:» и ссылки.
use strict; use warnings;
binmode STDOUT, ':raw';
local $/; my $c = <STDIN>;
my ($ru) = $c =~ /public static readonly IReadOnlyList<HelpArticle> Ru = new HelpArticle\[\]\s*\{(.*?)\r?\n    \};/s or die "нет массива Ru";
my @arts; my $cur; my $arr = -1;
while ($ru =~ /(new HelpArticle\()|(new\[\])|("(?:[^"\\]|\\.)*")/g) {
    if (defined $1) { $cur = { title => undef, a => [[], []] }; push @arts, $cur; $arr = -1; next }
    if (defined $2) { $arr++; next }
    my $s = substr($3, 1, -1);
    $s =~ s/\\"/"/g; $s =~ s/\\\\/\\/g;   # \u0001/\u0002 остаются литералами
    if (!defined $cur->{title}) { $cur->{title} = $s } else { push @{ $cur->{a}[$arr] }, $s }
}
for my $a (@arts) {
    print "# $a->{title}\n";
    print "$_\n" for @{ $a->{a}[0] };
    if (@{ $a->{a}[1] }) { print "См. также:\n"; print "$_\n" for @{ $a->{a}[1] }; }
}
