# Собрать word/document.xml из текста каталога: perl txt2docx.pl old_document.xml new.txt > document.xml
# Абзац с тем же текстом, что в старом документе, берётся как есть (оформление не теряется); новые и
# изменённые строятся по образцу (Heading1 – заголовок «# …», прочие – BodyText; жирный \u0001…\u0002).
use strict; use warnings;
my ($oldf, $txtf) = @ARGV;
open my $fh, '<:raw', $oldf or die; my $x = do { local $/; <$fh> }; close $fh;
open my $th, '<:raw', $txtf or die; my @lines = <$th>; close $th;
chomp @lines; s/\r$// for @lines;
my $B = "\\u0001"; my $E = "\\u0002";

sub unxml { my $s = shift; $s =~ s/&lt;/</g; $s =~ s/&gt;/>/g; $s =~ s/&quot;/"/g; $s =~ s/&apos;/'/g; $s =~ s/&amp;/&/g; return $s }
sub xml { my $s = shift; $s =~ s/&/&amp;/g; $s =~ s/</&lt;/g; $s =~ s/>/&gt;/g; return $s }

# Текст абзаца – тем же правилом, что docx2txt.pl.
sub ptext {
    my $p = shift;
    my $heading = $p =~ /w:pStyle w:val="Heading1"/;
    my ($text, $bold) = ('', 0);
    while ($p =~ /<w:r>(.*?)<\/w:r>/gs) {
        my $r = $1; my $b = $r =~ /<w:b\/>/ ? 1 : 0; my $t = '';
        while ($r =~ /<w:t(?: [^>]*)?>(.*?)<\/w:t>|(<w:tab\/>|<w:br\/>)/gs) { $t .= defined $1 ? unxml($1) : $2 eq '<w:br/>' ? '\\n' : "\t" }
        next if $t eq '';
        if ($b && !$bold) { $text .= $B; $bold = 1 }
        if (!$b && $bold) { $text .= $E; $bold = 0 }
        $text .= $t;
    }
    $text .= $E if $bold;
    return $heading ? "# $text" : $text;
}

my ($head, $body, $tail) = $x =~ /^(.*?<w:body>)(.*)(<w:sectPr.*)$/s or die "нет body";
my %old;  # текст → очередь абзацев
while ($body =~ /(<w:p[ >].*?<\/w:p>)/gs) { my $p = $1; my $t = ptext($p); $t =~ s/\s+$//; push @{ $old{$t} }, $p }

my $HP = '<w:pPr><w:pStyle w:val="Heading1"/><w:bidi w:val="0"/><w:jc w:val="left"/><w:rPr></w:rPr></w:pPr>';
my $BP = '<w:pPr><w:pStyle w:val="BodyText"/><w:bidi w:val="0"/><w:jc w:val="left"/><w:rPr></w:rPr></w:pPr>';
sub run { my ($t, $b) = @_; return '' if $t eq ''; my $sp = $t =~ /^\s|\s$/ ? ' xml:space="preserve"' : '';
          my $content = xml($t); $content =~ s/\\n/<\/w:t><w:br\/><w:t xml:space="preserve">/g;
          return '<w:r><w:rPr>' . ($b ? '<w:b/>' : '') . "</w:rPr><w:t$sp>" . $content . '</w:t></w:r>' }

my ($kept, $built) = (0, 0); my $out = '';
for my $l (@lines) {
    my $key = $l; $key =~ s/\s+$//;
    if ($old{$key} && @{ $old{$key} }) { $out .= shift @{ $old{$key} }; $kept++; next }
    $built++;
    if ($l =~ /^# (.*)$/) { $out .= "<w:p>$HP" . run($1, 0) . '</w:p>'; next }
    my $p = "<w:p>$BP";
    my @parts = split /(\\u0001|\\u0002)/, $l; my $b = 0;
    for my $part (@parts) {
        if ($part eq $B) { $b = 1; next } if ($part eq $E) { $b = 0; next }
        $p .= run($part, $b);
    }
    $out .= $p . '</w:p>';
}
print STDERR "абзацев: прежних $kept, новых $built\n";
binmode STDOUT, ':raw';
print $head, $out, $tail;
