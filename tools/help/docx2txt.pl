# Извлечь из word/document.xml текст глав: «# Заголовок», затем абзацы; жирный – \u0001…\u0002 (литералами).
use strict; use warnings;
binmode STDOUT, ':raw';
local $/; my $x = <STDIN>;
my $B = "\\u0001"; my $E = "\\u0002";
sub unxml { my $s = shift; $s =~ s/&lt;/</g; $s =~ s/&gt;/>/g; $s =~ s/&quot;/"/g; $s =~ s/&apos;/'/g; $s =~ s/&amp;/&/g; return $s }
while ($x =~ /(<w:p[ >].*?<\/w:p>)/gs) {
    my $p = $1;
    my $heading = $p =~ /w:pStyle w:val="Heading1"/;
    my $text = '';
    my $bold = 0;
    while ($p =~ /<w:r>(.*?)<\/w:r>/gs) {
        my $r = $1;
        my $b = $r =~ /<w:b\/>/ ? 1 : 0;
        my $t = '';
        while ($r =~ /<w:t(?: [^>]*)?>(.*?)<\/w:t>|(<w:tab\/>|<w:br\/>)/gs) { $t .= defined $1 ? unxml($1) : $2 eq '<w:br/>' ? '\\n' : "\t" }
        next if $t eq '';
        if ($b && !$bold) { $text .= $B; $bold = 1 }
        if (!$b && $bold) { $text .= $E; $bold = 0 }
        $text .= $t;
    }
    $text .= $E if $bold;
    print $heading ? "# $text\n" : "$text\n";
}
