use Mojolicious::Lite -signatures;

get '/' => sub ($c) {
    $c->render(text => 'HEY!');
};

get '/fleeting' => sub ($c) {
    $c->render(text => 'fragile');
};

app->start;
